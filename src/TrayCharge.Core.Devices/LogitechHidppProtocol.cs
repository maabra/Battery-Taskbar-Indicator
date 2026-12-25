using System.Text;
using TrayCharge.Core.Devices.Hid;

namespace TrayCharge.Core.Devices;

/// <summary>
/// Logitech receivers (Unifying, Bolt, Lightspeed; VID 0x046D) over HID++ 2.0.
///
/// Wire format, as in the Linux kernel's hid-logitech-hidpp.c and Solaar:
///   [report id, device index, feature index, (function &lt;&lt; 4) | software id, params...]
/// Requests go out as long reports (id 0x11, 20 bytes) so that request and reply share one
/// Windows collection. A reply echoes bytes 1-3; an error carries feature index 0xFF.
///
/// For each paired slot (1..6) the root feature (index 0) translates a feature id into the
/// slot's runtime index, then the battery is read with
///   0x1004 UNIFIED_BATTERY  function 1: [percent, level flags, status, external power]
///   0x1000 BATTERY_STATUS   function 0: [percent, next step, status]
/// and the name and type with 0x0005 DEVICE_NAME.
///
/// SAFETY: only these read-only queries are ever sent; nothing is paired or configured.
/// </summary>
public sealed class LogitechHidppVendorProtocol : IVendorBatteryProtocol, IVendorBatteryDialogue
{
    public const ushort VendorUsagePage = 0xFF00;
    public const byte LongReportId = 0x11;
    public const int LongReportLength = 20;
    /// <summary>Marks our requests; the kernel uses 1, so replies to it are not mistaken for ours.</summary>
    public const byte SoftwareId = 0x0B;
    public const ushort DeviceNameFeature = 0x0005;
    public const ushort BatteryStatusFeature = 0x1000;
    public const ushort UnifiedBatteryFeature = 0x1004;

    /// <summary>A Unifying or Bolt receiver pairs up to six devices.</summary>
    public const int SlotCount = 6;

    private const int ReplyTimeoutMs = 300;
    private const byte ErrorFeatureIndex = 0xFF;

    /// <summary>Name and type never change for a slot's device, so they are asked for once.</summary>
    private readonly Dictionary<int, (string Name, DeviceCategory? Category)> _identities = new();

    public string Name => "VendorHid";
    public string VidToken => "046d";

    /// <summary>Receiver product ids, from Solaar's base_usb.py.</summary>
    public IReadOnlySet<string> Pids { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "c52b", "c532",                                                 // Unifying
        "c548",                                                         // Bolt
        "c52c", "c52f", "c531", "c534",                                 // Nano
        "c539", "c53a", "c53d", "c53f", "c541", "c545", "c547", "c54d", // Lightspeed
    };

    public bool MatchesCollection(ushort usagePage, ushort inputReportLength, ushort outputReportLength)
        => usagePage == VendorUsagePage && inputReportLength == LongReportLength && outputReportLength == LongReportLength;

    public IReadOnlyList<byte[]> BuildQueries(ushort usagePage, ushort inputReportLength, ushort outputReportLength) => [];
    public VendorReading? Parse(int queryIndex, ushort usagePage, ReadOnlySpan<byte> response) => null; // see Read

    public string FallbackName(string vid, string pid) => $"Logitech Wireless Device ({pid.ToUpperInvariant()})";

    public IReadOnlyList<VendorReading> Read(IHidChannel channel, CancellationToken ct)
    {
        var readings = new List<VendorReading>();
        for (var slot = 1; slot <= SlotCount; slot++)
        {
            ct.ThrowIfCancellationRequested();
            if (ReadBattery(channel, slot, ct) is not { } reading) continue;

            if (!_identities.TryGetValue(slot, out var identity) && ReadIdentity(channel, slot, ct) is { } fresh)
                _identities[slot] = identity = fresh;
            readings.Add(reading with { Slot = slot, Model = identity.Name, Category = identity.Category });
        }
        return readings;
    }

    private static VendorReading? ReadBattery(IHidChannel channel, int slot, CancellationToken ct)
    {
        // No answer at all to the first lookup means an empty slot or a sleeping device.
        if (Request(channel, slot, 0, 0, ct, Hi(UnifiedBatteryFeature), Lo(UnifiedBatteryFeature)) is not { } root) return null;
        if (root[0] != 0)
            return Request(channel, slot, root[0], 1, ct) is { } unified ? ParseUnified(unified) : null;

        return FeatureIndex(channel, slot, BatteryStatusFeature, ct) is { } index &&
               Request(channel, slot, index, 0, ct) is { } status
            ? ParseStatus(status)
            : null;
    }

    /// <summary>0x1004 reply. Devices without a fuel gauge leave the percentage 0 and only set a level flag.</summary>
    internal static VendorReading? ParseUnified(ReadOnlySpan<byte> p)
    {
        if (p.Length < 3 || p[0] > 100) return null;
        int percent = p[0] != 0 ? p[0] : p[1] switch { 8 => 100, 4 => 55, 2 => 15, 1 => 5, _ => 0 };
        if (p[2] == 3) percent = 100;
        return new VendorReading(percent, p[2] is 1 or 2 or 3, ConnectionType.HidWireless24Ghz, null,
            PercentKnown: percent > 0 || p[2] == 0);
    }

    /// <summary>0x1000 reply: status 0 discharging, 1 recharging, 2 almost full, 3 full, 4 slow recharge, 5+ errors.</summary>
    internal static VendorReading? ParseStatus(ReadOnlySpan<byte> p)
    {
        if (p.Length < 3 || p[0] > 100) return null;
        var status = p[2];
        // While charging many devices report 0 % because they cannot measure the level.
        var percent = status == 3 ? 100 : (int)p[0];
        return new VendorReading(percent, status is >= 1 and <= 4, ConnectionType.HidWireless24Ghz, null,
            PercentKnown: percent > 0);
    }

    private static (string Name, DeviceCategory? Category)? ReadIdentity(IHidChannel channel, int slot, CancellationToken ct)
    {
        if (FeatureIndex(channel, slot, DeviceNameFeature, ct) is not { } index) return null;
        if (Request(channel, slot, index, 0, ct) is not { } lengthReply) return null;

        var length = Math.Min((int)lengthReply[0], 64);
        var bytes = new List<byte>(length);
        while (bytes.Count < length)
        {
            if (Request(channel, slot, index, 1, ct, (byte)bytes.Count) is not { } part) return null;
            bytes.AddRange(part.Take(length - bytes.Count));
        }

        var name = MacNativeParsing.SanitizeDeviceName(Encoding.UTF8.GetString(bytes.ToArray()));
        if (name is null) return null;
        if (!name.StartsWith("Logi", StringComparison.OrdinalIgnoreCase)) name = $"Logitech {name}";

        DeviceCategory? category = Request(channel, slot, index, 2, ct)?[0] switch
        {
            0 or 2 => DeviceCategory.Keyboard,    // keyboard, numpad
            3 or 4 or 5 => DeviceCategory.Mouse,  // mouse, touchpad, trackball
            8 => DeviceCategory.Headset,
            _ => null
        };
        return (name, category);
    }

    private static byte? FeatureIndex(IHidChannel channel, int slot, ushort feature, CancellationToken ct)
        => Request(channel, slot, 0, 0, ct, Hi(feature), Lo(feature)) is { } reply && reply[0] != 0 ? reply[0] : null;

    /// <summary>Sends one request and returns the 16 parameter bytes of its reply, or null on error or timeout.</summary>
    private static byte[]? Request(IHidChannel channel, int slot, byte featureIndex, byte function, CancellationToken ct, params byte[] parameters)
    {
        var call = (byte)((function << 4) | SoftwareId);
        var request = new byte[LongReportLength];
        request[0] = LongReportId;
        request[1] = (byte)slot;
        request[2] = featureIndex;
        request[3] = call;
        parameters.CopyTo(request, 4);
        if (!channel.Write(request)) return null;

        var deadline = Environment.TickCount64 + ReplyTimeoutMs;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var left = (int)(deadline - Environment.TickCount64);
            if (left <= 0 || channel.Read(left) is not { } r) return null;
            if (r.Length < LongReportLength || r[0] != LongReportId || r[1] != slot) continue; // someone else's traffic
            if (r[2] == ErrorFeatureIndex && r[3] == featureIndex && r[4] == call) return null;
            if (r[2] == featureIndex && r[3] == call) return r[4..LongReportLength];
        }
    }

    private static byte Hi(ushort value) => (byte)(value >> 8);
    private static byte Lo(ushort value) => (byte)value;
}
