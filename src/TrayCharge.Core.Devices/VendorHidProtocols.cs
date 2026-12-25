namespace TrayCharge.Core.Devices;

/// <summary>A battery reading produced by a vendor HID protocol parser.</summary>
public readonly record struct VendorReading(
    int Percent,
    bool Charging,
    ConnectionType Connection,
    string? Model,
    int? VoltageMv = null,
    bool PercentKnown = true,
    int Slot = 0,
    DeviceCategory? Category = null)
{
    // Slot: position behind a receiver that serves several devices; 0 for one-to-one links.

    public bool IsSane => Percent is >= 0 and <= 100;
}

/// <summary>
/// One vendor-specific 2.4 GHz / raw-HID battery protocol (e.g. ATK-VXE receivers,
/// Flydigi DInput pads). Implementations are pure data + parsing only: the Windows
/// provider owns enumeration, opening handles, overlapped I/O and caching, so a new
/// supported brand is a ~40-line entry here instead of a whole new provider.
/// SAFETY: BuildQueries must only ever contain read-only battery queries.
/// </summary>
public interface IVendorBatteryProtocol
{
    /// <summary>Short identifier used as the device Source and in diagnostics.</summary>
    string Name { get; }

    /// <summary>Lower-case 4-hex vendor id token searched in the HID interface path ("vid_XXXX").</summary>
    string VidToken { get; }

    /// <summary>Product ids to accept, or null for every PID under <see cref="VidToken"/>.</summary>
    IReadOnlySet<string>? Pids { get; }

    /// <summary>True when this HID collection (from HidP_GetCaps) is the vendor battery collection.</summary>
    bool MatchesCollection(ushort usagePage, ushort inputReportLength, ushort outputReportLength);

    /// <summary>
    /// Read-only output reports to try, in order. The provider transacts each one and
    /// hands the response (plus its index and the collection's usage page) to <see cref="Parse"/>.
    /// </summary>
    IReadOnlyList<byte[]> BuildQueries(ushort usagePage, ushort inputReportLength, ushort outputReportLength);

    /// <summary>Parses one response; returns null when it is not a plausible battery reading.</summary>
    VendorReading? Parse(int queryIndex, ushort usagePage, ReadOnlySpan<byte> response);

    /// <summary>True when the protocol talks through HID feature reports (SetFeature/GetFeature) instead of input/output reports.</summary>
    bool UsesFeatureReports => false;

    /// <summary>True when the device reports battery spontaneously in input reports (gamepads, passive receivers); the provider only listens.</summary>
    bool IsPassive => false;

    /// <summary>Parses one passive input report; returns null when it carries no battery reading.</summary>
    VendorReading? ParsePassive(ReadOnlySpan<byte> report, ushort inputReportLength, string pid) => null;

    /// <summary>Extra time (ms) to keep reading frames after the write until one parses (multi-frame replies like Raigor's streamed status page).</summary>
    int ReadRetryDeadlineMs => 0;

    /// <summary>Additional vendor id tokens for the same protocol (e.g. a rebranded dongle VID); VidToken still applies.</summary>
    IReadOnlyList<string>? VidTokens => null;

    /// <summary>How many times a feature query is retried before giving up (busy receivers need retries).</summary>
    int MaxAttempts => 1;

    /// <summary>Delay (ms) between SetFeature and GetFeature; some dongles need time to prepare the reply (e.g. Lamzu's 100 ms).</summary>
    int FeatureReadDelayMs => 0;

    /// <summary>Connection type for a product id; wired variants of wireless mice report USB instead of the 2.4 GHz link.</summary>
    ConnectionType ConnectionFor(string pid) => ConnectionType.HidWireless24Ghz;

    /// <summary>Read-only feature-report queries; only used when <see cref="UsesFeatureReports"/> is true.</summary>
    IReadOnlyList<byte[]> BuildFeatureQueries(ushort featureReportLength, string pid) => [];

    /// <summary>Fallback display name when the HID product string is empty.</summary>
    string FallbackName(string vid, string pid);

    /// <summary>
    /// Parse with product-id context; for protocols that key per-receiver state or
    /// distinguish wired/wireless variants by pid (e.g. ZOWIE's charge-trend and cable detection).
    /// </summary>
    VendorReading? Parse(int queryIndex, ushort usagePage, ReadOnlySpan<byte> response, string pid) => Parse(queryIndex, usagePage, response);

    /// <summary>True when the matched command collection needs a sibling reply collection: the provider writes the query here but listens for the reply on the sibling (ZOWIE DW split-channel).</summary>
    bool UsesSplitChannels => false;

    /// <summary>Matches the sibling collection a <see cref="UsesSplitChannels"/> protocol reads its replies from.</summary>
    bool MatchesReplyCollection(ushort usagePage, ushort inputReportLength, ushort outputReportLength) => false;

    /// <summary>How long (ms) to listen for split-channel reply frames after writing the query.</summary>
    int SplitReadDeadlineMs => 0;

    /// <summary>Final display-name override (product string in hand); return null to keep the product/model/fallback chain.</summary>
    string? NameFor(string? productName, string vid, string pid) => null;
}

/// <summary>
/// A protocol that needs a back-and-forth conversation (each request depends on the previous
/// reply) or serves several devices behind one receiver. It drives the channel itself.
/// </summary>
public interface IVendorBatteryDialogue
{
    /// <summary>Runs the read-only conversation; returns one reading per device that answered.</summary>
    IReadOnlyList<VendorReading> Read(Hid.IHidChannel channel, CancellationToken ct);
}

/// <summary>Every vendor protocol, in probing order. Adding a brand means adding one entry here.</summary>
public static class VendorProtocols
{
    public static readonly IReadOnlyList<IVendorBatteryProtocol> All =
    [
        new VxeVendorProtocol(),
        new FlydigiVendorProtocol(),
        new LogitechHidppVendorProtocol(),
        new RazerVendorProtocol(),
        new RaigorVendorProtocol(),
        new PlayStationVendorProtocol(),
        new SwitchProVendorProtocol(),
        new LamzuVendorProtocol(),
        new VgnZhouVendorProtocol(),
        new ZowieEcCwVendorProtocol(),
        new ZowieDwVendorProtocol(),
        new MchoseMouseVendorProtocol(),
        new MchoseKeyboardVendorProtocol(),
    ];
}

/// <summary>
/// Razer 2.4 GHz dongle battery protocol (VID 0x1532), feature-report based.
/// Layout of the 90-byte razer_report from OpenRazer's razercommon.h, preceded by report id 0:
/// status, transaction id (0x1F for current mice), 2 x remaining packets, protocol type, data
/// size, class 0x07, command 0x80 (battery level, argument 1 = 0..255) or 0x84 (charging flag),
/// 80 argument bytes, XOR checksum over report bytes 2..87, reserved.
/// Only read-only queries are ever sent.
/// </summary>
public sealed class RazerVendorProtocol : IVendorBatteryProtocol
{
    public const byte MouseTid = 0x1F;
    public const byte ClassBattery = 0x07;
    public const byte IdBattery = 0x80;
    public const byte IdCharging = 0x84;

    public string Name => "VendorHid";
    public string VidToken => "1532";
    public IReadOnlySet<string>? Pids => null;

    /// <summary>Feature reports are device-level; accept the generic desktop collection.</summary>
    public bool MatchesCollection(ushort usagePage, ushort inputReportLength, ushort outputReportLength)
        => usagePage == 0x0001;

    public IReadOnlyList<byte[]> BuildQueries(ushort usagePage, ushort inputReportLength, ushort outputReportLength)
        => [];

    public bool UsesFeatureReports => true;
    public int MaxAttempts => 6;

    public IReadOnlyList<byte[]> BuildFeatureQueries(ushort featureReportLength, string pid)
        => [Build(IdBattery), Build(IdCharging)];

    private static byte[] Build(byte id)
    {
        var rep = new byte[91]; // rep[0] is the report id
        var a = rep.AsSpan(1);
        a[1] = MouseTid;
        a[5] = 0x02;
        a[6] = ClassBattery;
        a[7] = id;
        byte crc = 0;
        for (var i = 2; i < 88; i++) crc ^= a[i];
        a[88] = crc;
        return rep;
    }

    public VendorReading? Parse(int queryIndex, ushort usagePage, ReadOnlySpan<byte> response)
    {
        if (response.Length < 91) return null;
        var a = response[1..]; // response[0] is the report id
        if (a[0] != 0x02) return null; // busy (0x01), error, or a foreign mailbox reply
        if (a[1] != MouseTid) return null;

        byte crc = 0;
        for (var i = 2; i < 88; i++) crc ^= a[i];
        if (crc != a[88]) return null;
        if (a[6] != ClassBattery) return null;

        if (queryIndex == 0 && a[7] == IdBattery)
        {
            var pct = (a[9] * 100 + 127) / 255;
            return new VendorReading(pct, false, ConnectionType.HidWireless24Ghz, null);
        }

        if (queryIndex == 1 && a[7] == IdCharging)
            return new VendorReading(0, a[9] == 0x01, ConnectionType.HidWireless24Ghz, null, PercentKnown: false);

        return null;
    }

    public string FallbackName(string vid, string pid) => "Razer Device";
}

/// <summary>
/// ATK / VXE receiver protocol (VID 0x373B) wrapped into the vendor registry.
/// Delegates to the pure helpers in <see cref="VxeProtocol"/>; behavior unchanged.
/// </summary>
public sealed class VxeVendorProtocol : IVendorBatteryProtocol
{
    public string Name => "VendorHid";
    public string VidToken => "373b";
    public IReadOnlySet<string>? Pids => null;

    public bool MatchesCollection(ushort usagePage, ushort inputReportLength, ushort outputReportLength)
        => (usagePage == VxeProtocol.UsagePageA && inputReportLength == VxeProtocol.ReportLengthA && outputReportLength == VxeProtocol.ReportLengthA)
        || (usagePage == VxeProtocol.UsagePageB && inputReportLength == VxeProtocol.ReportLengthB && outputReportLength == VxeProtocol.ReportLengthB);

    public IReadOnlyList<byte[]> BuildQueries(ushort usagePage, ushort inputReportLength, ushort outputReportLength)
        => usagePage == VxeProtocol.UsagePageA
            ? [VxeProtocol.BuildRequestA(VxeProtocol.CommandFullReport), VxeProtocol.BuildRequestA(VxeProtocol.CommandAlternate)]
            : [VxeProtocol.BuildRequestB()];

    public VendorReading? Parse(int queryIndex, ushort usagePage, ReadOnlySpan<byte> response)
    {
        if (usagePage == VxeProtocol.UsagePageA)
        {
            var cmd = queryIndex == 0 ? VxeProtocol.CommandFullReport : VxeProtocol.CommandAlternate;
            var r = VxeProtocol.ParseResponseA(response, cmd);
            if (r is not { } vr || !vr.IsSane) return null;
            return new VendorReading(vr.Percent, vr.Charging, ConnectionType.HidWireless24Ghz, null, vr.VoltageMv);
        }

        if (usagePage == VxeProtocol.UsagePageB)
        {
            var pct = VxeProtocol.ParseResponseB(response);
            return pct is { } p && p <= 100
                ? new VendorReading(p, false, ConnectionType.HidWireless24Ghz, null)
                : null;
        }

        return null;
    }

    public string FallbackName(string vid, string pid) => $"VXE Wireless Mouse ({pid.ToUpperInvariant()})";
}

/// <summary>
/// Flydigi pads in DirectInput mode (VID 0x04B4, PID 0x2412 — Cypress VID) are queried
/// for their device info and the battery is read out of the reply. Spec recovered from
/// the public flydigi-controller / flydigi-linux projects (Vader 3 Pro verified there).
///
/// Request (report ID 0x05, 12 bytes): 05 EC 00 00 ... (GetDeviceInfo, read-only).
/// Reply: the command echo 0xEC sits at byte 15 when the report ID is prepended
/// (hidapi-style) or at byte 14 when it is not; both layouts are accepted.
/// Relative to the echo index e: DeviceID = e-12, Battery = e-4, ConnectionType = e-2.
/// The battery byte is an ADC value on a 98..114 scale (98 = 0 %, 114 = 100 %),
/// matching the reference implementation; ConnectionType 1 means USB-wired.
/// SAFETY: only the read-only GetDeviceInfo query is ever sent.
/// </summary>
public sealed class FlydigiVendorProtocol : IVendorBatteryProtocol
{
    public const byte ReportId = 0x05;
    public const byte CommandGetDeviceInfo = 0xEC;

    /// <summary>Raw ADC battery scale endpoints: below 98 clamps to 0 %, above 114 to 100 %.</summary>
    public const int BatteryScaleMin = 98;
    public const int BatteryScaleMax = 114;

    private static readonly Dictionary<byte, string> KnownModels = new()
    {
        [19] = "Flydigi APEX 2",
        [20] = "Flydigi F1",
        [21] = "Flydigi F1",
        [22] = "Flydigi F1 Pro",
        [23] = "Flydigi F1 Pro",
        [24] = "Flydigi K1",
        [25] = "Flydigi FP1",
        [80] = "Flydigi Vader 3 Pro",
    };

    public string Name => "VendorHid";
    public string VidToken => "04b4";
    public IReadOnlySet<string>? Pids { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "2412" };

    public bool MatchesCollection(ushort usagePage, ushort inputReportLength, ushort outputReportLength)
        // The vendor collection is not identified by usage page; any collection that can
        // carry a 12-byte output report is tried (non-vendor writes simply fail or time out).
        => outputReportLength >= 12;

    public IReadOnlyList<byte[]> BuildQueries(ushort usagePage, ushort inputReportLength, ushort outputReportLength)
    {
        var buffer = new byte[12];
        buffer[0] = ReportId;
        buffer[1] = CommandGetDeviceInfo;
        return [buffer];
    }

    public VendorReading? Parse(int queryIndex, ushort usagePage, ReadOnlySpan<byte> response)
    {
        if (response.Length < 16) return null;

        // Locate the command echo: byte 15 with a prepended report ID, byte 14 without.
        int echo;
        if (response[15] == CommandGetDeviceInfo) echo = 15;
        else if (response[14] == CommandGetDeviceInfo) echo = 14;
        else return null;

        if (echo - 12 < 0) return null;
        var deviceId = response[echo - 12];
        var rawBattery = response[echo - 4];
        var connectionType = response[echo - 2];

        var clamped = Math.Clamp((int)rawBattery, BatteryScaleMin, BatteryScaleMax);
        var percent = (int)Math.Round(100.0 * (clamped - BatteryScaleMin) / (BatteryScaleMax - BatteryScaleMin));
        if (percent is < 0 or > 100) return null;

        var wired = connectionType == 1;
        var model = KnownModels.TryGetValue(deviceId, out var m) ? m : null;
        return new VendorReading(
            percent,
            Charging: wired, // USB-wired pads report their charge state through this byte
            Connection: wired ? ConnectionType.UsbWired : ConnectionType.Bluetooth,
            Model: model);
    }

    public string FallbackName(string vid, string pid) => "Flydigi Wireless Controller";

    /// <summary>Maps a device id to a known model name, or null for unknown ids.</summary>
    public static string? ModelName(byte deviceId) => KnownModels.TryGetValue(deviceId, out var m) ? m : null;
}

/// <summary>
/// Fantech Raigor III / Raigor II WG10 and other cheap 2.4 GHz mice on the reused
/// Sharkoon 1EA7:0066 / 0064 (also 32C2:0064 / 0066) dongle. The vendor collection
/// (usage page 0xFFB5, usage 0x0001, 8-byte in/out reports) answers the query
/// [B5 05 00 00 00 00 00 00] by streaming its 256-byte status page as frames
/// [B5 05 addr 04 d0 d1 d2 d3]; chunk 0x94 carries [id3, state, percent]. The dongle
/// also pushes wake/heartbeat frames [B5 67 id[4] state level]. This firmware does not
/// report charging. Protocol: github.com/tuttizpro218/t20-battery, verified live on
/// a Fantech Raigor III dongle 1EA7:0066.
/// </summary>
public sealed class RaigorVendorProtocol : IVendorBatteryProtocol
{
    public string Name => "Raigor";
    public string VidToken => "1ea7";
    public IReadOnlyList<string>? VidTokens => ["32c2"];
    public IReadOnlySet<string>? Pids => null;

    public bool MatchesCollection(ushort usagePage, ushort inputReportLength, ushort outputReportLength)
        => usagePage == 0xFFB5 && inputReportLength == 8 && outputReportLength == 8;

    public IReadOnlyList<byte[]> BuildQueries(ushort usagePage, ushort inputReportLength, ushort outputReportLength)
        => [[0xB5, 0x05, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00]];

    /// <summary>The dongle streams the status page as many 8-byte frames; keep reading until one parses.</summary>
    public int ReadRetryDeadlineMs => 1200;

    public VendorReading? Parse(int queryIndex, ushort usagePage, ReadOnlySpan<byte> response)
    {
        if (response.Length < 8 || response[0] != 0xB5) return null;
        if (response[1] == 0x05 && response[2] == 0x94 && response[3] == 0x04 && response[6] <= 100)
            return new VendorReading(response[6], false, ConnectionType.HidWireless24Ghz, null);
        if (response[1] == 0x67 && response[7] <= 100)
            return new VendorReading(response[7], false, ConnectionType.HidWireless24Ghz, null);
        return null;
    }

    public string FallbackName(string vid, string pid) => "2.4 GHz Mouse";
}

/// <summary>
/// Sony DualShock 4 / DualSense / DualSense Edge (VID 054C) over USB or Bluetooth. The battery
/// rides in the regular input report:
///   DS4: USB report 0x01 byte 30, Bluetooth report 0x11 byte 32 — bits 0-3 level (0-10), bit 4 cable.
///   DualSense: USB report 0x01 byte 53, Bluetooth report 0x31 byte 54 — bits 0-3 level (0-10), bits 4-7 state.
/// Passive: nothing is ever written (over Bluetooth, reading a feature report would switch the pad to
/// full reports and break other programs); if the pad only sends reduced reports the level stays unknown.
/// Layout reference: Linux drivers/hid/hid-playstation.c.
/// </summary>
public sealed class PlayStationVendorProtocol : IVendorBatteryProtocol
{
    private static readonly HashSet<string> AllPids = new(StringComparer.OrdinalIgnoreCase)
        { "05c4", "09cc", "0ba0", "0ce6", "0df2" };
    private static readonly HashSet<string> Ds4Pids = new(StringComparer.OrdinalIgnoreCase)
        { "05c4", "09cc", "0ba0" };

    public string Name => "PlayStation";
    public string VidToken => "054c";
    public IReadOnlySet<string>? Pids => AllPids;

    public bool MatchesCollection(ushort usagePage, ushort inputReportLength, ushort outputReportLength)
        => usagePage == 0x01; // the gamepad collection

    public IReadOnlyList<byte[]> BuildQueries(ushort usagePage, ushort inputReportLength, ushort outputReportLength) => [];

    public bool IsPassive => true;

    public VendorReading? ParsePassive(ReadOnlySpan<byte> report, ushort inputReportLength, string pid)
    {
        if (report.Length < 1) return null;
        var bt = inputReportLength > 64;

        if (Ds4Pids.Contains(pid))
        {
            var at = report[0] switch { 0x01 => 30, 0x11 => 32, _ => -1 };
            if (at < 0 || report.Length <= at) return null;
            if (report[0] == 0x01 && bt) return null; // reduced Bluetooth report: no battery byte
            var level = report[at] & 0x0F;
            var cable = (report[at] & 0x10) != 0;
            if (pid == "0ba0" && report[at] == 0) return null; // wireless adapter without a controller
            // A real DS4 on USB is powered by that cable. Pads that only emulate a DS4 over their own
            // 2.4 GHz dongle leave the byte at 0, so their level is unknown.
            if (!bt && !cable && pid != "0ba0") return null;
            var pct = cable ? (level >= 11 ? 100 : level * 10) : Math.Clamp(level * 10 + 5, 0, 100);
            var charging = cable && level < 11;
            var connection = bt ? ConnectionType.Bluetooth : pid == "0ba0" ? ConnectionType.UsbHid : ConnectionType.UsbWired;
            return new VendorReading(pct, charging, connection, "DualShock 4");
        }
        else
        {
            var at = report[0] switch { 0x01 => 53, 0x31 => 54, _ => -1 };
            if (at < 0 || report.Length <= at) return null;
            if (report[0] == 0x01 && bt) return null;
            var level = report[at] & 0x0F;
            var state = report[at] >> 4;
            var pct = Math.Clamp(level * 10 + 5, 0, 100);
            var charging = state == 0x1;
            if (state == 0x2) { pct = 100; charging = true; }
            var name = pid == "0df2" ? "DualSense Edge" : "DualSense";
            return new VendorReading(pct, charging, bt ? ConnectionType.Bluetooth : ConnectionType.UsbHid, name);
        }
    }

    public VendorReading? Parse(int queryIndex, ushort usagePage, ReadOnlySpan<byte> response) => null; // passive only

    public string FallbackName(string vid, string pid) => "Wireless Controller";
}

/// <summary>
/// Nintendo Switch Pro controllers (057E:2009), including the GameSir Tarantula Pro over its
/// 2.4 GHz receiver in Switch mode. Byte 2 of full input report 0x30: bits 7-5 are the battery
/// level (0-4) and bit 4 indicates charging. Passive listen only — Steam Input or another host
/// must have enabled full reports. Reference: SDL's SDL_hidapi_switch.c.
/// </summary>
public sealed class SwitchProVendorProtocol : IVendorBatteryProtocol
{
    public string Name => "SwitchPro";
    public string VidToken => "057e";
    public IReadOnlySet<string>? Pids { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "2009" };

    public bool MatchesCollection(ushort usagePage, ushort inputReportLength, ushort outputReportLength)
        => usagePage == 0x01 && inputReportLength >= 13;

    public IReadOnlyList<byte[]> BuildQueries(ushort usagePage, ushort inputReportLength, ushort outputReportLength) => [];

    public bool IsPassive => true;

    public VendorReading? ParsePassive(ReadOnlySpan<byte> report, ushort inputReportLength, string pid)
    {
        if (report.Length < 13 || report[0] != 0x30) return null;
        var level = (report[2] & 0xE0) >> 5;
        if (level > 4) return null;
        var charging = (report[2] & 0x10) != 0 && level < 4;
        return new VendorReading(25 * level, charging, ConnectionType.UsbHid, "Nintendo Switch Pro Controller");
    }

    public VendorReading? Parse(int queryIndex, ushort usagePage, ReadOnlySpan<byte> response) => null; // passive only

    public string FallbackName(string vid, string pid) => "Nintendo Switch Pro Controller";
}

/// <summary>
/// LAMZU wireless mice (Maya X, Maya, Tachi, Inca, Paro, Thorn, Atlantis, Orcus ...) on their
/// own vendor ids 373E and 37B0. Protocol from LAMZU's Aurora web driver ("IsNewProtocol" models,
/// cross-checked against the BatteryHub lamzu.cpp driver):
///   SET_FEATURE report 0, 65 bytes: [3]=0x02 [4]=0x02 [6]=0x83
///   ~100 ms later GET_FEATURE report 0: the reply carries 0xA1 then the same 0x02/0x83 tags,
///   followed by charging (1 = on cable) and percent. A reply may or may not include the
///   leading report-id byte; both layouts are accepted. Percent 0 from a dongle means the mouse
///   is not linked (off / out of range), so the reading is flagged PercentKnown=false.
/// SAFETY: the query only requests a battery status; nothing is written to the device.
/// </summary>
public sealed class LamzuVendorProtocol : IVendorBatteryProtocol
{
    /// <summary>Product ids that mean the mouse itself is on the USB cable (not the dongle).</summary>
    private static readonly HashSet<string> CablePids = new(StringComparer.OrdinalIgnoreCase)
    {
        "0005", "0007", "0009", "0011", "0017", "001c", "001f", "0021", "0025", "0028", "002c",
        "0030", "0034", "0038", "003a", "003c", "003e", "0040", "0042", "0044", "0046", "0050",
        "0052", "0056",
    };

    /// <summary>Model names from lamzu.net/Config/env-models.json, keyed by "vid:pid".</summary>
    private static readonly Dictionary<string, string> Models = new(StringComparer.OrdinalIgnoreCase)
    {
        ["373e:001c"] = "LAMZU Maya X", ["373e:001d"] = "LAMZU Maya X", ["373e:001e"] = "LAMZU Maya X",
        ["373e:0016"] = "LAMZU Maya X V2",
        ["37b0:001f"] = "LAMZU Maya X V2",
        ["37b0:0005"] = "LAMZU Tachi", ["37b0:000b"] = "LAMZU Tachi", ["37b0:000c"] = "LAMZU Tachi",
        ["37b0:001c"] = "LAMZU Tachi Lite", ["37b0:001e"] = "LAMZU Tachi Lite",
        ["37b0:0009"] = "LAMZU Inca", ["37b0:000f"] = "LAMZU Inca", ["37b0:0010"] = "LAMZU Inca",
        ["37b0:0011"] = "LAMZU Maya", ["37b0:0013"] = "LAMZU Maya", ["37b0:0015"] = "LAMZU Maya",
        ["37b0:0007"] = "LAMZU Paro", ["37b0:000d"] = "LAMZU Paro", ["37b0:000e"] = "LAMZU Paro",
        ["37b0:0017"] = "LAMZU Thorn", ["37b0:0019"] = "LAMZU Thorn", ["37b0:001b"] = "LAMZU Thorn",
        ["37b0:0021"] = "LAMZU Thorn V2", ["37b0:0003"] = "LAMZU Thorn V2", ["37b0:0023"] = "LAMZU Thorn V2",
        ["37b0:0030"] = "LAMZU Thorn V2", ["37b0:0032"] = "LAMZU Thorn V2", ["37b0:0040"] = "LAMZU Thorn V2",
        ["37b0:0025"] = "LAMZU Atlantis OG Champion", ["37b0:0027"] = "LAMZU Atlantis OG Champion",
        ["37b0:0028"] = "LAMZU Atlantis Mini", ["37b0:002b"] = "LAMZU Atlantis Mini", ["37b0:002a"] = "LAMZU Atlantis Mini",
        ["37b0:003e"] = "LAMZU Atlantis Mini", ["37b0:003f"] = "LAMZU Atlantis Mini",
        ["37b0:002c"] = "LAMZU Maya M", ["37b0:0052"] = "LAMZU Maya M",
        ["37b0:003a"] = "LAMZU Maya X", ["37b0:003b"] = "LAMZU Maya X", ["37b0:0044"] = "LAMZU Maya X",
        ["37b0:003c"] = "LAMZU Maya", ["37b0:0050"] = "LAMZU Maya",
        ["37b0:0042"] = "LAMZU Orcus", ["37b0:0056"] = "LAMZU Orcus",
        ["37b0:0046"] = "LAMZU Mini", ["37b0:0054"] = "LAMZU Mini",
    };

    public string Name => "VendorHid";
    public string VidToken => "373e";
    public IReadOnlyList<string>? VidTokens => ["37b0"];
    public IReadOnlySet<string>? Pids => null;

    /// <summary>Accept the mouse (page 1) and any vendor-defined collection; feature capability decides at probe time.</summary>
    public bool MatchesCollection(ushort usagePage, ushort inputReportLength, ushort outputReportLength)
        => usagePage == 0x0001 || usagePage >= 0xFF00;

    public IReadOnlyList<byte[]> BuildQueries(ushort usagePage, ushort inputReportLength, ushort outputReportLength) => [];

    public bool UsesFeatureReports => true;
    public int FeatureReadDelayMs => 100;

    public IReadOnlyList<byte[]> BuildFeatureQueries(ushort featureReportLength, string pid)
    {
        var req = new byte[featureReportLength];
        req[3] = 0x02;
        req[4] = 0x02;
        req[6] = 0x83;
        return [req];
    }

    public VendorReading? Parse(int queryIndex, ushort usagePage, ReadOnlySpan<byte> response)
    {
        if (response.Length < 10) return null;
        int chg, pct;
        if (response[1] == 0xA1 && response[4] == 0x02 && response[6] == 0x83)
        {
            chg = response[7];
            pct = response[8];
        }
        else if (response[0] == 0xA1 && response[3] == 0x02 && response[5] == 0x83)
        {
            chg = response[6];
            pct = response[7];
        }
        else
        {
            return null;
        }

        if (pct > 100) return null;
        // 0 from a dongle means "not linked" rather than a real 0 % reading.
        return new VendorReading(pct, chg == 1, ConnectionType.HidWireless24Ghz, null, null, pct != 0);
    }

    public ConnectionType ConnectionFor(string pid)
        => CablePids.Contains(pid) ? ConnectionType.UsbHid : ConnectionType.HidWireless24Ghz;

    public string FallbackName(string vid, string pid)
        => Models.TryGetValue($"{vid}:{pid}", out var name) ? name : "LAMZU wireless mouse";
}

/// <summary>
/// VGN headsets on the "ZHOU" protocol (VID 372E) — currently the VGN OMNISOUND (ZHOUTING)
/// headset on its 2.4 GHz dongle (372E:10BB), control collection 000C:0001 (32-byte input,
/// 64-byte output). Protocol from VGN's V HUB renderer bundle (HidServe.getBattery), verified
/// on a ZHOUTING dongle and cross-checked against the BatteryHub vgn.cpp driver:
///   output report ID 0x55, payload [0]=0x65 [1]=0x01 (read battery, read-only);
///   the reply is the next input report: 0x55 0x65 &lt;percent&gt; (or unnumbered: 0x65 &lt;percent&gt;).
///   No charging bit is known, so charging stays false. SAFETY: read-only query.
/// </summary>
public sealed class VgnZhouVendorProtocol : IVendorBatteryProtocol
{
    public const byte ReportId = 0x55;
    public const byte ReadBattery = 0x65;

    public string Name => "VendorHid";
    public string VidToken => "372e";
    public IReadOnlySet<string>? Pids { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "10bb" };

    public bool MatchesCollection(ushort usagePage, ushort inputReportLength, ushort outputReportLength)
        => usagePage == 0x000C && inputReportLength >= 3 && outputReportLength >= 63;

    public IReadOnlyList<byte[]> BuildQueries(ushort usagePage, ushort inputReportLength, ushort outputReportLength)
    {
        var q = new byte[Math.Max((int)outputReportLength, 4)];
        q[0] = ReportId;
        q[1] = ReadBattery;
        q[2] = 0x01;
        return [q];
    }

    /// <summary>The battery frame can arrive behind other notifications; keep listening briefly.</summary>
    public int ReadRetryDeadlineMs => 300;

    public VendorReading? Parse(int queryIndex, ushort usagePage, ReadOnlySpan<byte> response)
    {
        int pct;
        if (response.Length >= 3 && response[0] == ReportId && response[1] == ReadBattery) pct = response[2];
        else if (response.Length >= 2 && response[0] == ReadBattery) pct = response[1];
        else return null;

        return pct <= 100
            ? new VendorReading(pct, false, ConnectionType.HidWireless24Ghz, null)
            : null;
    }

    public string FallbackName(string vid, string pid) => "VGN OMNISOUND (ZHOUTING)";
}

/// <summary>
/// BenQ ZOWIE wireless mice (VID 0x04A5). ZOWIE ships no software; these vendor commands were
/// reverse-engineered by the community (github.com/yleshchuk/zowie-battery and
/// github.com/IgnacioBarb/zowie-battery-tray, both mirrored in BatteryHub's zowie.cpp).
/// Only the read-only battery query below is ever sent — other EC-CW commands reboot the
/// receiver and unpair the mouse.
/// </summary>
public static class ZowieDischarge
{
    // Voltage -> percent anchors taken from the mouse's own LED thresholds (10 / 25 / 50 %).
    private static readonly int[] MvAnchors = [4200, 4000, 3890, 3760, 3680, 3500];
    private static readonly int[] PctAnchors = [100, 75, 50, 25, 10, 0];

    /// <summary>Interpolates discharge percent from cell voltage (mirrors BatteryHub's Interpolate).</summary>
    public static int Percent(int mv)
    {
        if (mv >= MvAnchors[0]) return PctAnchors[0];
        for (var i = 1; i < MvAnchors.Length; i++)
        {
            if (mv >= MvAnchors[i])
            {
                var span = MvAnchors[i - 1] - MvAnchors[i];
                return PctAnchors[i] + (PctAnchors[i - 1] - PctAnchors[i]) * (mv - MvAnchors[i]) / (span != 0 ? span : 1);
            }
        }
        return PctAnchors[^1];
    }
}

/// <summary>
/// ZOWIE EC-CW series (EC1/EC2/EC3-CW). Unnumbered 64-byte output report [00 A5 03]; the reply is
/// [mV lo][mV hi][percent] — mV is 0 when the mouse is not linked. Pid 8005 is the USB cable
/// (charging), 8006 the 2.4 GHz receiver. The Enhanced Receiver declares its collection on usage
/// page 00FF instead of FFxx.
/// </summary>
public sealed class ZowieEcCwVendorProtocol : IVendorBatteryProtocol
{
    public string Name => "ZOWIE EC-CW";
    public string VidToken => "04a5";
    public IReadOnlySet<string>? Pids { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "8005", "8006" };

    public bool MatchesCollection(ushort usagePage, ushort inputReportLength, ushort outputReportLength)
        => (usagePage >= 0xFF00 || usagePage == 0x00FF) && outputReportLength == 65;

    public IReadOnlyList<byte[]> BuildQueries(ushort usagePage, ushort inputReportLength, ushort outputReportLength)
        => [[0x00, 0xA5, 0x03]];

    public VendorReading? Parse(int queryIndex, ushort usagePage, ReadOnlySpan<byte> response)
        => Parse(queryIndex, usagePage, response, "0000"); // provider always passes the real pid

    public VendorReading? Parse(int queryIndex, ushort usagePage, ReadOnlySpan<byte> response, string pid)
    {
        if (response.Length < 3) return null;
        var mv = response[0] | (response[1] << 8);
        if (mv != 0 && (mv < 3000 || mv > 4500)) return null; // not a battery reply
        var charging = pid == "8005"; // sitting on the cable
        var connection = charging ? ConnectionType.UsbHid : ConnectionType.HidWireless24Ghz;
        if (mv == 0) return new VendorReading(0, charging, connection, null, 0, PercentKnown: false); // not linked
        var pct = response[2] is >= 1 and <= 100 ? response[2] : ZowieDischarge.Percent(mv);
        return new VendorReading(pct, charging, connection, null, mv);
    }

    public ConnectionType ConnectionFor(string pid) => pid == "8005" ? ConnectionType.UsbHid : ConnectionType.HidWireless24Ghz;

    public string FallbackName(string vid, string pid) => "ZOWIE EC-CW";
}

/// <summary>
/// ZOWIE DW series (U2-DW, S2-DW …) and U2. Split-channel: output report 08 [B4 15] goes to the
/// command collection on usage page FF03 (outLen 16); the reply arrives as input report 09 on the
/// sibling collection on usage page FF04 (inLen 16): mV = ([1] * 256 + [2]) * 10, [4] == 0xC8.
/// Pid 800A is the DW receiver and 8008 the U2 receiver; any other pid means the mouse is on the
/// cable. Charging over the radio is inferred from the voltage trend (same rules as
/// zowie-battery-tray): a rise of 50 mV above the lowest reading means it went on the dock, a
/// drop of 20 mV below the highest means it came off.
/// </summary>
public sealed class ZowieDwVendorProtocol : IVendorBatteryProtocol
{
    /// <summary>Charging guess from the voltage trend of one receiver. Only touched by the polling thread.</summary>
    private sealed class ChargeTrend
    {
        private bool _started, _charging;
        private int _peak, _trough;

        public bool Update(int mv)
        {
            if (!_started)
            {
                _started = true;
                _charging = mv >= 4250; // a resting Li-ion cell never sits above ~4.2 V
                _peak = _trough = mv;
            }
            else if (_charging)
            {
                if (mv > _peak) _peak = mv;
                if (mv <= _peak - 20) { _charging = false; _trough = mv; }
            }
            else
            {
                if (mv < _trough) _trough = mv;
                if (mv >= _trough + 50) { _charging = true; _peak = mv; }
            }
            return _charging;
        }
    }

    private readonly Dictionary<string, ChargeTrend> _trends = new(StringComparer.OrdinalIgnoreCase);

    public string Name => "ZOWIE DW";
    public string VidToken => "04a5";
    public IReadOnlySet<string>? Pids => null; // any ZOWIE pid exposing the DW collections

    public bool UsesSplitChannels => true;
    public int SplitReadDeadlineMs => 1500;

    public bool MatchesCollection(ushort usagePage, ushort inputReportLength, ushort outputReportLength)
        => usagePage == 0xFF03 && outputReportLength == 16;

    public bool MatchesReplyCollection(ushort usagePage, ushort inputReportLength, ushort outputReportLength)
        => usagePage == 0xFF04 && inputReportLength == 16;

    public IReadOnlyList<byte[]> BuildQueries(ushort usagePage, ushort inputReportLength, ushort outputReportLength)
        => [[0x08, 0xB4, 0x15]];

    public VendorReading? Parse(int queryIndex, ushort usagePage, ReadOnlySpan<byte> response)
        => Parse(queryIndex, usagePage, response, "0000"); // provider always passes the real pid

    public VendorReading? Parse(int queryIndex, ushort usagePage, ReadOnlySpan<byte> response, string pid)
    {
        if (response.Length < 5 || response[0] != 0x09) return null;
        if (response[1] == 0xE6 || response[4] != 0xC8) return null; // error frame / not a battery reply
        var mv = (response[1] * 256 + response[2]) * 10;
        var cable = pid is not ("800a" or "8008"); // 800A: DW receiver, 8008: U2 receiver
        var connection = cable ? ConnectionType.UsbHid : ConnectionType.HidWireless24Ghz;
        if (mv == 0) return new VendorReading(0, false, connection, null, 0, PercentKnown: false); // not linked
        var charging = cable;
        if (!cable)
        {
            if (!_trends.TryGetValue(pid, out var trend)) _trends[pid] = trend = new ChargeTrend();
            charging = trend.Update(mv);
        }
        return new VendorReading(ZowieDischarge.Percent(mv), charging, connection, null, mv);
    }

    public ConnectionType ConnectionFor(string pid) => pid is "800a" or "8008" ? ConnectionType.HidWireless24Ghz : ConnectionType.UsbHid;

    public string? NameFor(string? productName, string vid, string pid)
    {
        if (pid == "8008") return "ZOWIE U2"; // its receiver only reports "BenQ ZOWIE Gaming Mouse"
        return string.IsNullOrEmpty(productName) || productName.Contains("Receiver", StringComparison.OrdinalIgnoreCase)
            ? "ZOWIE DW mouse"
            : null;
    }

    public string FallbackName(string vid, string pid) => pid == "8008" ? "ZOWIE U2" : "ZOWIE DW mouse";
}

/// <summary>
/// MCHOSE mouse battery protocol (VID 0x5253, Realtek-based A7 / A7 V2 / L7 / M7 / AX5 /
/// K7 Ultra / A5 V2 / G3 Ultra generation). Feature report 0x11, 65 bytes: the query is
/// command 0x0600 (little-endian 00 06) bitwise inverted to F9 FF with the remainder padded
/// 0xFF — the FULL report length must be written or the HID stack rejects it (error 87).
/// Reply: drop the first two bytes, XOR the rest with 0xFF; byte 11 of the inverted stream is
/// the battery level (old firmware: raw 1–10 means 10–100 %, newer firmware reports 0–100
/// directly) and adjacent status bytes carry the charge flag. Cross-checked against three
/// independent captures: marsuyone/mchose-battery-tray (real-device hexdump), 0xTosz/mousewatch
/// (feature 0x11 0x06 polling) and Rapou7/offline-mchose's RE guide. The header carries the
/// device VID little-endian (0x5253 → 53 52), which doubles as a foreign-reply guard.
/// NOTE: Protocol V2 mice (A5 V3 / K7 V2, 0x4D output packets, cmd 0x0900) are a different
/// generation and are intentionally NOT guessed here.
/// </summary>
public sealed class MchoseMouseVendorProtocol : IVendorBatteryProtocol
{
    public const byte ReportId = 0x11;
    public const byte QueryCmdLo = 0xF9; // ~0x06
    public const byte QueryCmdHi = 0xFF; // ~0x00

    public string Name => "VendorHid";
    public string VidToken => "5253";
    public IReadOnlySet<string>? Pids => null;

    /// <summary>The A7's vendor feature interface lives on usage page 0xFF01 (WebHID capture).</summary>
    public bool MatchesCollection(ushort usagePage, ushort inputReportLength, ushort outputReportLength)
        => usagePage == 0xFF01;

    public IReadOnlyList<byte[]> BuildQueries(ushort usagePage, ushort inputReportLength, ushort outputReportLength)
        => [];

    public bool UsesFeatureReports => true;
    public int MaxAttempts => 3;

    public IReadOnlyList<byte[]> BuildFeatureQueries(ushort featureReportLength, string pid)
    {
        var rep = new byte[featureReportLength];
        rep[0] = ReportId;
        rep[1] = QueryCmdLo;
        for (var i = 2; i < rep.Length; i++) rep[i] = QueryCmdHi;
        return [rep];
    }

    public VendorReading? Parse(int queryIndex, ushort usagePage, ReadOnlySpan<byte> response)
    {
        if (response.Length < 14 || response[0] != ReportId) return null;

        // Drop the report id + leading command byte, then invert the payload (XOR 0xFF).
        Span<byte> s = stackalloc byte[response.Length - 2];
        for (var i = 2; i < response.Length; i++) s[i - 2] = (byte)(response[i] ^ 0xFF);

        // Header = device VID little-endian (0x5253 → 53 52); guards against foreign replies.
        if (s[0] != 0x53 || s[1] != 0x52) return null;

        var raw = s[11];
        var pct = raw switch
        {
            0 => 0,
            >= 1 and <= 10 => raw * 10, // old firmware: raw 1–10 means 10–100 %
            >= 11 and <= 100 => raw,   // new firmware: direct percent
            _ => -1,
        };
        if (pct < 0) return null;

        // Charge flag: adjacent status bytes on either side of the level byte; only 0/1 trusted.
        var charging = (s[10] == 0x01) || (s.Length > 12 && s[12] == 0x01);

        return new VendorReading(pct, charging, ConnectionType.HidWireless24Ghz, null);
    }

    public string FallbackName(string vid, string pid) => "MCHOSE Mouse";
}

/// <summary>
/// MCHOSE G87 keyboard battery protocol (VID 0x41E4, PID 0x2001, Compx-based). A 20-byte
/// output report (13 4A 01 00 00 …) on the vendor collection (usage page 0xFF02) triggers a
/// status reply whose byte 5 is the live battery level (direct 0–100). Captured by
/// marsuyone/mchose-battery-tray from the official WebHID web driver's
/// getBattery.wirelessCommand. WARNING (their hard-won lesson): the 0xFF04 feature 0x06
/// returns full-charge CAPACITY (three 0x64 bytes), not the live level — never use it.
/// </summary>
public sealed class MchoseKeyboardVendorProtocol : IVendorBatteryProtocol
{
    public const byte ReportId = 0x13;
    public const byte Magic = 0x4A;

    public string Name => "VendorHid";
    public string VidToken => "41e4";
    public IReadOnlySet<string>? Pids => null;

    /// <summary>Vendor command collection: usage page 0xFF02 with a 20-byte output report.
    /// (ZOWIE EC-CW also uses 0xFF02 but with a 65-byte report and a different VID.)</summary>
    public bool MatchesCollection(ushort usagePage, ushort inputReportLength, ushort outputReportLength)
        => usagePage == 0xFF02 && outputReportLength == 20;

    public IReadOnlyList<byte[]> BuildQueries(ushort usagePage, ushort inputReportLength, ushort outputReportLength)
    {
        var q = new byte[20];
        q[0] = ReportId;
        q[1] = Magic;
        q[2] = 0x01;
        return [q]; // bytes 3..19 stay 0x00
    }

    public VendorReading? Parse(int queryIndex, ushort usagePage, ReadOnlySpan<byte> response)
    {
        if (response.Length < 6) return null;
        if (response[0] != ReportId || response[1] != Magic || response[2] != 0x01 || response[3] != 0x00) return null;

        var raw = response[5];
        var pct = raw switch
        {
            0 => 0,
            >= 1 and <= 100 => raw, // direct percent (0x34 = 52 %, 0x64 = 100 % at full charge)
            _ => -1,
        };
        if (pct < 0) return null;

        return new VendorReading(pct, false, ConnectionType.HidWireless24Ghz, null);
    }

    public string FallbackName(string vid, string pid) => "MCHOSE G87";
}
