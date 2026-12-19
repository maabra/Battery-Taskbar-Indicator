namespace TrayCharge.Core.Devices;

/// <summary>A battery reading produced by a vendor HID protocol parser.</summary>
public readonly record struct VendorReading(
    int Percent,
    bool Charging,
    ConnectionType Connection,
    string? Model,
    int? VoltageMv = null)
{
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

    /// <summary>Fallback display name when the HID product string is empty.</summary>
    string FallbackName(string pid);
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

    public string FallbackName(string pid) => $"VXE Wireless Mouse ({pid.ToUpperInvariant()})";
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

    public string FallbackName(string pid) => "Flydigi Wireless Controller";

    /// <summary>Maps a device id to a known model name, or null for unknown ids.</summary>
    public static string? ModelName(byte deviceId) => KnownModels.TryGetValue(deviceId, out var m) ? m : null;
}
