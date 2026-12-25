namespace TrayCharge.Core.Devices.Hid;

/// <summary>
/// Platform-neutral half of the vendor HID support: matches collections to protocols, runs the
/// read-only battery conversation and turns the answer into devices. The Windows and Linux
/// providers only enumerate collections and move bytes, so everything decided here is
/// unit-tested without hardware.
/// </summary>
public sealed class VendorHidScanner
{
    /// <summary>A sleeping device does not answer; its last reading stands in for this long.</summary>
    public static readonly TimeSpan CacheGrace = TimeSpan.FromMinutes(10);

    /// <summary>After this many fruitless scans a silent device is only asked every <see cref="SilentRetry"/>.</summary>
    public const int SilentScansBeforeBackoff = 3;
    public static readonly TimeSpan SilentRetry = TimeSpan.FromMinutes(2);

    private const int DefaultReplyTimeoutMs = 800;
    private const int PassiveListenMs = 700;

    private readonly IReadOnlyList<IVendorBatteryProtocol> _protocols;
    private readonly DiagnosticsLog? _log;
    private readonly Func<DateTimeOffset> _clock;
    private readonly object _gate = new();
    private readonly Dictionary<string, (Device Device, DateTimeOffset At)> _cache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (int Scans, DateTimeOffset Last)> _silent = new(StringComparer.Ordinal);

    public VendorHidScanner(IReadOnlyList<IVendorBatteryProtocol> protocols, DiagnosticsLog? log = null, Func<DateTimeOffset>? clock = null)
    {
        _protocols = protocols;
        _log = log;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public static bool Handles(IVendorBatteryProtocol protocol, string vid, string pid)
        => (protocol.VidToken.Equals(vid, StringComparison.OrdinalIgnoreCase) ||
            protocol.VidTokens?.Contains(vid, StringComparer.OrdinalIgnoreCase) == true) &&
           (protocol.Pids is not { } pids || pids.Contains(pid));

    /// <summary>Forgets cached readings and back-off, e.g. after the system resumed from sleep.</summary>
    public void Reset()
    {
        lock (_gate)
        {
            _cache.Clear();
            _silent.Clear();
        }
    }

    /// <summary>Queries every supported receiver or device among <paramref name="collections"/>.</summary>
    public IReadOnlyList<Device> Scan(IReadOnlyList<IHidCollection> collections, CancellationToken ct = default)
    {
        lock (_gate)
        {
            var results = new List<Device>();
            var present = new HashSet<string>(StringComparer.Ordinal);

            foreach (var group in collections.GroupBy(c => $"{c.Vid}:{c.Pid}", StringComparer.Ordinal))
            {
                var first = group.First();
                var protocols = _protocols.Where(p => Handles(p, first.Vid, first.Pid)).ToList();
                if (protocols.Count == 0) continue;

                ct.ThrowIfCancellationRequested();
                present.Add(group.Key);
                results.AddRange(ScanReceiver(group.Key, group.ToList(), protocols, ct));
            }

            // Unplugged receivers start fresh when they come back.
            foreach (var key in _silent.Keys.Where(k => !present.Contains(k)).ToList()) _silent.Remove(key);
            foreach (var key in _cache.Keys.Where(k => !present.Contains(ReceiverOf(k))).ToList()) _cache.Remove(key);
            return results;
        }
    }

    private static string ReceiverOf(string cacheKey) => cacheKey[..cacheKey.LastIndexOf('#')];

    private IEnumerable<Device> ScanReceiver(string receiver, List<IHidCollection> collections,
        List<IVendorBatteryProtocol> protocols, CancellationToken ct)
    {
        var now = _clock();
        if (_silent.TryGetValue(receiver, out var silence) &&
            silence.Scans >= SilentScansBeforeBackoff && now - silence.Last < SilentRetry)
            return [];

        var found = Probe(collections, protocols, ct);
        var devices = new Dictionary<string, Device>(StringComparer.Ordinal);
        foreach (var (slot, device) in found)
        {
            var key = $"{receiver}#{slot}";
            if (device.BatteryPct.HasValue) _cache[key] = (device, now);
            devices[key] = device;
        }

        // Fill in devices that are asleep, or linked without a readable level, from the cache.
        foreach (var (key, cached) in _cache)
        {
            if (ReceiverOf(key) != receiver || now - cached.At > CacheGrace) continue;
            if (!devices.TryGetValue(key, out var live) || live.BatteryPct is null) devices[key] = cached.Device;
        }

        if (devices.Count > 0) _silent.Remove(receiver);
        else _silent[receiver] = (silence.Scans + 1, now);
        return devices.Values;
    }

    /// <summary>Tries each protocol on each collection until one of them answers.</summary>
    private List<(int Slot, Device Device)> Probe(List<IHidCollection> collections, List<IVendorBatteryProtocol> protocols, CancellationToken ct)
    {
        foreach (var collection in collections)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var channel = collection.Open();
                if (channel is null) continue;
                foreach (var protocol in protocols)
                {
                    var caps = channel.Caps;
                    if (!protocol.MatchesCollection(caps.UsagePage, caps.InputLength, caps.OutputLength)) continue;

                    var readings = Converse(channel, collection, collections, protocol, ct);
                    if (readings.Count > 0)
                        return readings.Select(r => (r.Slot, BuildDevice(channel, collection, protocol, r))).ToList();
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                _log?.Info("VendorHid", $"{collection.Vid}:{collection.Pid} not usable: {ex.Message}");
            }
        }
        return [];
    }

    private static IReadOnlyList<VendorReading> Converse(IHidChannel channel, IHidCollection collection,
        List<IHidCollection> siblings, IVendorBatteryProtocol protocol, CancellationToken ct)
    {
        if (protocol is IVendorBatteryDialogue dialogue) return dialogue.Read(channel, ct);

        var reading = protocol.IsPassive ? Listen(channel, collection, protocol, ct)
            : protocol.UsesSplitChannels ? QuerySplit(channel, collection, siblings, protocol, ct)
            : protocol.UsesFeatureReports ? QueryFeature(channel, collection, protocol, ct)
            : Query(channel, collection, protocol, ct);
        return reading is { } r ? [r] : [];
    }

    private static VendorReading? Query(IHidChannel channel, IHidCollection collection, IVendorBatteryProtocol protocol, CancellationToken ct)
    {
        var caps = channel.Caps;
        var queries = protocol.BuildQueries(caps.UsagePage, caps.InputLength, caps.OutputLength);
        for (var i = 0; i < queries.Count; i++)
        {
            if (!channel.Write(Pad(queries[i], caps.OutputLength))) continue;
            // The first frame back can be an unrelated notification, so keep reading until one parses.
            var index = i;
            var reading = ReadUntil(channel, Math.Max(protocol.ReadRetryDeadlineMs, DefaultReplyTimeoutMs), ct,
                frame => protocol.Parse(index, caps.UsagePage, frame, collection.Pid));
            if (reading.HasValue) return reading;
        }
        return null;
    }

    private static VendorReading? Listen(IHidChannel channel, IHidCollection collection, IVendorBatteryProtocol protocol, CancellationToken ct)
        => ReadUntil(channel, PassiveListenMs, ct,
            frame => protocol.ParsePassive(frame, channel.Caps.InputLength, collection.Pid));

    /// <summary>
    /// Split-channel conversation (ZOWIE DW/U2): the query goes to the command collection, the
    /// reply arrives on a sibling collection of the same receiver.
    /// </summary>
    private static VendorReading? QuerySplit(IHidChannel command, IHidCollection collection,
        List<IHidCollection> siblings, IVendorBatteryProtocol protocol, CancellationToken ct)
    {
        var caps = command.Caps;
        foreach (var sibling in siblings)
        {
            if (sibling.Id == collection.Id) continue;
            using var reply = sibling.Open();
            if (reply is null || !protocol.MatchesReplyCollection(reply.Caps.UsagePage, reply.Caps.InputLength, reply.Caps.OutputLength))
                continue;

            foreach (var query in protocol.BuildQueries(caps.UsagePage, caps.InputLength, caps.OutputLength))
            {
                if (!command.Write(Pad(query, caps.OutputLength))) return null;
                var reading = ReadUntil(reply, protocol.SplitReadDeadlineMs, ct,
                    frame => protocol.Parse(0, caps.UsagePage, frame, collection.Pid));
                if (reading.HasValue) return reading;
            }
            return null;
        }
        return null;
    }

    /// <summary>
    /// Feature-report conversation. Several queries can each contribute a part (Razer answers
    /// level and charging separately), so their readings are merged.
    /// </summary>
    private static VendorReading? QueryFeature(IHidChannel channel, IHidCollection collection, IVendorBatteryProtocol protocol, CancellationToken ct)
    {
        var length = channel.Caps.FeatureLength;
        if (length == 0) return null;

        VendorReading? merged = null;
        foreach (var (query, index) in protocol.BuildFeatureQueries(length, collection.Pid).Select((q, i) => (q, i)))
        {
            if (query.Length > length) return null; // not this protocol's collection
            for (var attempt = 0; attempt < protocol.MaxAttempts; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                if (!channel.SetFeature(Pad(query, length))) return merged;
                if (protocol.FeatureReadDelayMs > 0) Thread.Sleep(protocol.FeatureReadDelayMs);
                if (channel.GetFeature(query[0], length) is { } reply &&
                    protocol.Parse(index, channel.Caps.UsagePage, reply, collection.Pid) is { IsSane: true } part)
                {
                    merged = Merge(merged, part);
                    break;
                }
                Thread.Sleep(15); // give a busy receiver time before retrying
            }
        }
        return merged is { } m ? m with { Connection = protocol.ConnectionFor(collection.Pid) } : null;
    }

    private static VendorReading Merge(VendorReading? first, VendorReading next)
    {
        if (first is not { } f) return next;
        var level = f.PercentKnown ? f : next;
        return level with { Charging = f.Charging || next.Charging, PercentKnown = f.PercentKnown || next.PercentKnown };
    }

    private static VendorReading? ReadUntil(IHidChannel channel, int deadlineMs, CancellationToken ct, Func<byte[], VendorReading?> parse)
    {
        var deadline = Environment.TickCount64 + deadlineMs;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var left = (int)(deadline - Environment.TickCount64);
            if (left <= 0 || channel.Read(left) is not { } frame) return null;
            if (parse(frame) is { IsSane: true } reading) return reading;
        }
    }

    /// <summary>The HID stack rejects output reports shorter than the collection declares.</summary>
    internal static byte[] Pad(byte[] report, int length)
    {
        if (report.Length >= length) return report;
        var padded = new byte[length];
        report.CopyTo(padded, 0);
        return padded;
    }

    private static Device BuildDevice(IHidChannel channel, IHidCollection collection, IVendorBatteryProtocol protocol, VendorReading reading)
    {
        // Behind a shared receiver the product string names the receiver, not the device.
        var product = reading.Slot > 0 ? null : channel.ProductName;
        var name = protocol.NameFor(product, collection.Vid, collection.Pid) ?? product ?? reading.Model
                   ?? protocol.FallbackName(collection.Vid, collection.Pid);
        var guessed = DeviceFingerprint.GuessCategory(name);
        var identity = reading.Slot > 0 ? $"{name}#{reading.Slot}" : name;

        return new Device
        {
            Id = DeviceFingerprint.Compute(guessed, protocol.VidToken, collection.Pid, identity),
            Name = name,
            Category = reading.Category ?? guessed,
            // An unknown level must stay unknown: showing 0 % would raise a false emergency alert.
            BatteryPct = reading.PercentKnown ? reading.Percent : null,
            ChargingState = !reading.Charging ? ChargingState.Discharging
                : reading is { PercentKnown: true, Percent: >= 100 } ? ChargingState.Full
                : ChargingState.Charging,
            ConnectionType = reading.Connection,
            VoltageMv = reading.VoltageMv is > 0 ? reading.VoltageMv : null,
            Source = protocol.Name
        };
    }
}
