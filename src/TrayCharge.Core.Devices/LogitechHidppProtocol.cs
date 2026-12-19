namespace TrayCharge.Core.Devices;

/// <summary>
/// Logitech Unifying / Bolt receiver battery protocol over raw HID (VID 0x046D).
///
/// Spec: Logitech's public HID++ 2.0 documentation, cross-checked against Solaar,
/// libratbag, OpenLogi and the community BatteryLevels implementation
/// (wolf123450/BatteryLevels, verified on MX Vertical / MX Keys over Unifying).
///
/// Wire format (short request, report ID 0x10, 8 bytes on the wire):
///   [0x10, slot, featureHi, featureLo, (func &lt;&lt; 4) | swId, p0, p1, p2]
/// Replies arrive as long reports (ID 0x11, 20 bytes); payload byte 0 is at
/// response index 4 (indices 0..3 are report id / device flags).
///
/// Flow per paired-device slot (1..6):
///   1. getFeature — root feature 0x0001, function 0, params = target feature id.
///      Reply byte 4 = runtime feature index (0 = device does not have it).
///   2. battery — feature = runtime index, function 0 (getBatteryLevelStatus).
///      Reply byte 4 = charge %, byte 5 = next lower step, byte 6 = status:
///      0 discharging, 1 recharging, 2 almost full, 3 full, 4 slow recharge,
///      5 invalid battery, 6 thermal error, 7 other.
///      Quirk: status 3 with 0 % means "charge complete" reported after a full
///      top-up reset -> normalised to 100 % (matches Solaar / OpenLogi behaviour).
///
/// The query list is built lazily per probe: the battery query for a slot can only
/// be assembled once the getFeature reply has revealed that slot's runtime index,
/// so <see cref="BuildQueries"/> returns an indexer that computes each report on
/// access. SAFETY: only read-only feature queries are ever sent — nothing is
/// paired, unpaired, reconfigured or written to the device.
///
/// Known limitation (v1): one Unifying/Bolt receiver yields ONE device entry — the
/// first slot that answers. Showing every paired mouse/keyboard on the same
/// receiver needs a provider change (multiple devices per interface path).
/// </summary>
public sealed class LogitechHidppVendorProtocol : IVendorBatteryProtocol
{
    /// <summary>Vendor usage page every HID++ report lives on.</summary>
    public const ushort VendorUsagePage = 0xFF00;
    public const byte ShortReportId = 0x10;
    public const byte LongReportId = 0x11;
    public const byte SoftwareId = 0x01;
    public const ushort RootFeature = 0x0001;
    public const ushort BatteryFeature = 0x1000;

    /// <summary>Unifying receivers pair up to six devices (slots 1..6).</summary>
    public const int SlotCount = 6;

    public string Name => "VendorHid";
    public string VidToken => "046d";

    /// <summary>Unifying and Bolt receiver PIDs (Logi Bolt adds c548-class receivers).</summary>
    public IReadOnlySet<string> Pids { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "c52b", "c52c", "c531", "c532", "c534", "c539", "c53a", "c548",
    };

    // Per-probe conversation state. The provider probes interface paths strictly
    // sequentially (it awaits each probe), and BuildQueries resets this at the
    // start of every probe, so a single slot of state is safe; the lock guards
    // against any future parallel probing.
    private readonly object _gate = new();
    private int _runtimeIndex;

    public bool MatchesCollection(ushort usagePage, ushort inputReportLength, ushort outputReportLength)
        => usagePage == VendorUsagePage;

    /// <summary>
    /// Builds the 2 x <see cref="SlotCount"/> query sequence. Even indices are
    /// getFeature probes, odd indices are battery reads that reuse the runtime
    /// index the previous (even) reply revealed — hence the lazy indexer.
    /// </summary>
    public IReadOnlyList<byte[]> BuildQueries(ushort usagePage, ushort inputReportLength, ushort outputReportLength)
    {
        lock (_gate) _runtimeIndex = 0;
        return new SlotQueries(this);
    }

    internal byte[] GetFeatureQuery(int slot)
        => BuildReport(slot, RootFeature, function: 0,
            p0: (byte)(BatteryFeature >> 8), p1: (byte)(BatteryFeature & 0xFF), p2: 0);

    internal byte[] BuildBatteryQuery(int slot)
    {
        lock (_gate)
            return BuildReport(slot, (ushort)_runtimeIndex, function: 0, 0, 0, 0);
    }

    private static byte[] BuildReport(int slot, ushort feature, byte function, byte p0, byte p1, byte p2)
        => [ShortReportId, (byte)slot, (byte)(feature >> 8), (byte)feature,
            (byte)((function << 4) | SoftwareId), p0, p1, p2];

    public VendorReading? Parse(int queryIndex, ushort usagePage, ReadOnlySpan<byte> response)
    {
        if (usagePage != VendorUsagePage) return null;
        if (response.Length < 8 || response[0] != LongReportId) return null;

        if (queryIndex % 2 == 0)
        {
            // getFeature reply: byte 4 is the runtime index (0 = unsupported).
            lock (_gate) _runtimeIndex = response[4];
            return null;
        }

        lock (_gate)
        {
            // getFeature reported no runtime index for this slot: the reply to the
            // battery query is an error frame, not a reading.
            if (_runtimeIndex == 0) return null;
        }

        var percent = response[4];
        var status = response[6];
        if (percent > 100) return null;

        // Firmware quirk: "charge complete" after a reset can report 0 %.
        if (status == 3 && percent == 0) percent = 100;

        var charging = status is >= 1 and <= 4;
        return new VendorReading(percent, charging, ConnectionType.HidWireless24Ghz, null);
    }

    public string FallbackName(string vid, string pid) => $"Logitech Wireless Device ({pid.ToUpperInvariant()})";

    /// <summary>
    /// Lazily computes each HID++ report so battery reads can carry the runtime
    /// feature index discovered by the preceding getFeature reply.
    /// </summary>
    private sealed class SlotQueries : IReadOnlyList<byte[]>
    {
        private readonly LogitechHidppVendorProtocol _owner;
        public SlotQueries(LogitechHidppVendorProtocol owner) => _owner = owner;

        public int Count => SlotCount * 2;

        public byte[] this[int index]
        {
            get
            {
                var slot = index / 2 + 1;
                return index % 2 == 0 ? _owner.GetFeatureQuery(slot) : _owner.BuildBatteryQuery(slot);
            }
        }

        public IEnumerator<byte[]> GetEnumerator()
        {
            for (var i = 0; i < Count; i++) yield return this[i];
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
