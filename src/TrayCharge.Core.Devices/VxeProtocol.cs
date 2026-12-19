namespace TrayCharge.Core.Devices;

/// <summary>
/// Pure request-building and response-parsing helpers for the ATK / VXE 2.4 GHz
/// receiver battery protocol (VID 0x373B). Reverse-engineered from the public
/// OpenVXE / vxe-battery-tray documentation and verified against real hardware
/// by those projects. Windows does not surface a battery reading for these
/// dongles, so the receiver's vendor protocol is queried directly over raw HID.
///
/// SAFETY: only read-only battery queries are defined here (report ID 0x08);
/// no configuration or firmware commands are ever sent.
///
/// Protocol A — vendor collection with usage page 0xFF02, 17-byte input/output
/// reports, report ID 0x08 (e.g. "Wireless mouse -1k dongle", VID_373B&PID_1085).
/// Protocol B — usage page 0xFF05, 64-byte reports, report ID 0x08
/// (NANO receiver, VID_373B&PID_1216).
/// </summary>
public static class VxeProtocol
{
    public const byte ReportId = 0x08;
    public const ushort UsagePageA = 0xFF02;
    public const ushort ReportLengthA = 17;
    public const ushort UsagePageB = 0xFF05;
    public const ushort ReportLengthB = 64;

    /// <summary>Full-report command: percent (byte 6), charging flag (byte 7), voltage mV big-endian (bytes 8-9).</summary>
    public const byte CommandFullReport = 0x04;
    /// <summary>Alternate command used by some models: battery = byte 5 * 2, capped at 100.</summary>
    public const byte CommandAlternate = 0x17;

    public readonly record struct VxeReading(int Percent, bool Charging, int? VoltageMv, byte Command)
    {
        public bool IsSane => Percent is >= 0 and <= 100;
    }

    /// <summary>Builds the 17-byte output report for protocol A. Checksum = 0x4D - cmd.</summary>
    public static byte[] BuildRequestA(byte cmd)
    {
        var buffer = new byte[ReportLengthA];
        buffer[0] = ReportId;
        buffer[1] = cmd;
        buffer[ReportLengthA - 1] = (byte)(0x4D - cmd);
        return buffer;
    }

    /// <summary>
    /// Parses a protocol A input report. Returns null when the report is too short,
    /// has the wrong report ID, or carries an implausible percentage.
    /// </summary>
    public static VxeReading? ParseResponseA(ReadOnlySpan<byte> report, byte cmd)
    {
        if (report.Length < 2 || report[0] != ReportId) return null;

        if (cmd == CommandFullReport)
        {
            if (report.Length < 10) return null;
            var percent = report[6];
            if (percent > 100) return null;
            var charging = report[7] == 1;
            int? voltageMv = null;
            if (report[8] != 0 || report[9] != 0)
                voltageMv = (report[8] << 8) | report[9];
            return new VxeReading(percent, charging, voltageMv, cmd);
        }

        if (cmd == CommandAlternate)
        {
            if (report.Length < 6) return null;
            // Alternate models report a raw cell value; doubling maps it to 0..100.
            var percent = Math.Min(report[5] * 2, 100);
            return new VxeReading(percent, false, null, cmd);
        }

        return null;
    }

    /// <summary>Builds the 64-byte output request for protocol B (NANO receiver).</summary>
    public static byte[] BuildRequestB()
    {
        var buffer = new byte[ReportLengthB];
        buffer[0] = ReportId;
        buffer[1] = 0x7D;
        buffer[2] = 0x72;
        buffer[3] = 0x02;
        buffer[4] = 0x00;
        buffer[5] = 0x01;
        buffer[6] = 0x07;
        buffer[7] = 0x01;
        return buffer;
    }

    /// <summary>
    /// Parses a protocol B input report: valid when byte 1 == 0x72 and byte 5 == 0x07,
    /// in which case byte 7 holds the battery percentage (0..100).
    /// </summary>
    public static int? ParseResponseB(ReadOnlySpan<byte> report)
    {
        if (report.Length < 8 || report[1] != 0x72 || report[5] != 0x07) return null;
        var percent = report[7];
        return percent <= 100 ? percent : null;
    }
}
