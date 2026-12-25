namespace TrayCharge.Core.Devices.Hid;

/// <summary>
/// Shape of one HID top-level collection. Lengths follow the Windows convention on every
/// platform: they include the leading report-id byte, which is 0 for unnumbered reports.
/// </summary>
public readonly record struct HidCollectionCaps(
    ushort UsagePage, ushort InputLength, ushort OutputLength, ushort FeatureLength)
{
    /// <summary>HidP_GetCaps does not return 0 on success but this NTSTATUS.</summary>
    public const int HidpStatusSuccess = 0x00110000;

    /// <summary>Size of the native HIDP_CAPS structure: 32 consecutive USHORTs.</summary>
    public const int NativeSize = 64;

    /// <summary>
    /// Reads the native HIDP_CAPS layout (hidpi.h): Usage, UsagePage, InputReportByteLength,
    /// OutputReportByteLength, FeatureReportByteLength, … all USHORT.
    /// </summary>
    public static HidCollectionCaps FromNative(ReadOnlySpan<byte> caps)
    {
        if (caps.Length < 10) throw new ArgumentException("HIDP_CAPS buffer is too short.", nameof(caps));
        return new HidCollectionCaps(
            System.Runtime.InteropServices.MemoryMarshal.Read<ushort>(caps[2..]),
            System.Runtime.InteropServices.MemoryMarshal.Read<ushort>(caps[4..]),
            System.Runtime.InteropServices.MemoryMarshal.Read<ushort>(caps[6..]),
            System.Runtime.InteropServices.MemoryMarshal.Read<ushort>(caps[8..]));
    }
}

/// <summary>One HID top-level collection found on the system.</summary>
public interface IHidCollection
{
    /// <summary>Platform path; unique per collection.</summary>
    string Id { get; }
    /// <summary>Lower-case four-digit hex vendor id.</summary>
    string Vid { get; }
    /// <summary>Lower-case four-digit hex product id.</summary>
    string Pid { get; }

    /// <summary>Opens the collection, or returns null when it is gone or access is denied.</summary>
    IHidChannel? Open();
}

/// <summary>An open HID collection. All calls are synchronous and bounded by a timeout.</summary>
public interface IHidChannel : IDisposable
{
    HidCollectionCaps Caps { get; }
    string? ProductName { get; }

    /// <summary>Sends an output report; byte 0 is the report id.</summary>
    bool Write(byte[] report);

    /// <summary>
    /// Waits for the next input report. Numbered reports start with their id; for unnumbered
    /// reports the placeholder id byte is already removed. Null on timeout or error.
    /// </summary>
    byte[]? Read(int timeoutMs);

    bool SetFeature(byte[] report);

    /// <summary>Reads a feature report; byte 0 of the result is the report id.</summary>
    byte[]? GetFeature(byte reportId, int length);
}
