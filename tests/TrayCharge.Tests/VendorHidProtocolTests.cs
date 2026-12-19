using TrayCharge.Core.Devices;

namespace TrayCharge.Tests;

/// <summary>
/// Pure-parser tests for the vendor HID registry: the Flydigi DInput GetDeviceInfo
/// protocol and the VxeVendorProtocol wrapper around VxeProtocol.
/// </summary>
public sealed class VendorHidProtocolTests
{
    // ---------- FlydigiVendorProtocol: request building ----------

    [Fact]
    public void Flydigi_Query_IsReadOnlyGetDeviceInfo()
    {
        var q = new FlydigiVendorProtocol().BuildQueries(0, 64, 64);
        Assert.Single(q);
        Assert.Equal([0x05, 0xEC, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], q[0]);
    }

    [Fact]
    public void Flydigi_MatchesOnlyPads_WithOutputReports()
    {
        var p = new FlydigiVendorProtocol();
        Assert.True(p.MatchesCollection(0x0001, 64, 64));
        Assert.True(p.MatchesCollection(0xFF00, 12, 12));
        Assert.False(p.MatchesCollection(0x0001, 8, 8)); // too small for the 12-byte query
        Assert.Equal("04b4", p.VidToken);
        Assert.NotNull(p.Pids);
        Assert.Contains("2412", p.Pids!);
    }

    // ---------- FlydigiVendorProtocol: response parsing ----------

    /// <summary>Builds a reply with the echo at index 15 (report ID prepended, hidapi-style).</summary>
    private static byte[] ReplyWithReportId(byte deviceId, byte rawBattery, byte connection)
    {
        var buf = new byte[32];
        buf[0] = 0x05;              // report id
        buf[3] = deviceId;          // echo-12
        buf[11] = rawBattery;       // echo-4
        buf[13] = connection;       // echo-2
        buf[15] = 0xEC;             // echo
        return buf;
    }

    /// <summary>Builds a reply with the echo at index 14 (no report ID prepended).</summary>
    private static byte[] ReplyWithoutReportId(byte deviceId, byte rawBattery, byte connection)
    {
        var buf = new byte[32];
        buf[2] = deviceId;
        buf[10] = rawBattery;
        buf[12] = connection;
        buf[14] = 0xEC;
        return buf;
    }

    [Theory]
    [InlineData((byte)98, 0)]
    [InlineData((byte)106, 50)]
    [InlineData((byte)114, 100)]
    [InlineData((byte)50, 0)]    // below scale clamps to 0 %
    [InlineData((byte)200, 100)] // above scale clamps to 100 %
    public void Flydigi_Battery_AdcScale_MapsAndClamps(byte raw, int expected)
    {
        var r = new FlydigiVendorProtocol().Parse(0, 0, ReplyWithReportId(80, raw, 0));
        Assert.NotNull(r);
        Assert.Equal(expected, r!.Value.Percent);
    }

    [Fact]
    public void Flydigi_Parses_WithAndWithoutPrependedReportId()
    {
        var p = new FlydigiVendorProtocol();
        var a = p.Parse(0, 0, ReplyWithReportId(80, 114, 0));
        var b = p.Parse(0, 0, ReplyWithoutReportId(80, 114, 0));
        Assert.NotNull(a);
        Assert.NotNull(b);
        Assert.Equal(a!.Value.Percent, b!.Value.Percent);
    }

    [Fact]
    public void Flydigi_WiredConnection_ReportsChargingAndUsbWired()
    {
        var r = new FlydigiVendorProtocol().Parse(0, 0, ReplyWithReportId(80, 106, 1));
        Assert.NotNull(r);
        Assert.True(r!.Value.Charging);
        Assert.Equal(ConnectionType.UsbWired, r.Value.Connection);
    }

    [Fact]
    public void Flydigi_WirelessConnection_ReportsDischargingAndBluetooth()
    {
        var r = new FlydigiVendorProtocol().Parse(0, 0, ReplyWithReportId(80, 106, 2));
        Assert.NotNull(r);
        Assert.False(r!.Value.Charging);
        Assert.Equal(ConnectionType.Bluetooth, r.Value.Connection);
    }

    [Theory]
    [InlineData((byte)19, "Flydigi APEX 2")]
    [InlineData((byte)24, "Flydigi K1")]
    [InlineData((byte)80, "Flydigi Vader 3 Pro")]
    public void Flydigi_ModelNames_ResolveFromDeviceId(byte deviceId, string expected)
    {
        var r = new FlydigiVendorProtocol().Parse(0, 0, ReplyWithReportId(deviceId, 106, 0));
        Assert.NotNull(r);
        Assert.Equal(expected, r!.Value.Model);
        Assert.Equal(expected, FlydigiVendorProtocol.ModelName(deviceId));
    }

    [Fact]
    public void Flydigi_UnknownDeviceId_HasNullModel()
    {
        Assert.Null(FlydigiVendorProtocol.ModelName(200));
        var r = new FlydigiVendorProtocol().Parse(0, 0, ReplyWithReportId(200, 106, 0));
        Assert.NotNull(r);
        Assert.Null(r!.Value.Model);
    }

    [Fact]
    public void Flydigi_RejectsGarbage()
    {
        var p = new FlydigiVendorProtocol();
        Assert.Null(p.Parse(0, 0, []));                       // too short
        Assert.Null(p.Parse(0, 0, new byte[16]));             // no echo
        Assert.Null(p.Parse(0, 0, [.. new byte[15], 0x99]));  // wrong echo byte
        Assert.Null(p.Parse(0, 0, [0x05, 0xEC, 0, 0, 0]));    // truncated reply
    }

    // ---------- VxeVendorProtocol: registry wrapper ----------

    [Fact]
    public void Vxe_MatchesOnlyItsTwoReceiverCollections()
    {
        var p = new VxeVendorProtocol();
        Assert.True(p.MatchesCollection(VxeProtocol.UsagePageA, VxeProtocol.ReportLengthA, VxeProtocol.ReportLengthA));
        Assert.True(p.MatchesCollection(VxeProtocol.UsagePageB, VxeProtocol.ReportLengthB, VxeProtocol.ReportLengthB));
        Assert.False(p.MatchesCollection(0x0001, 64, 64)); // plain mouse collection
        Assert.False(p.MatchesCollection(VxeProtocol.UsagePageA, VxeProtocol.ReportLengthB, VxeProtocol.ReportLengthB));
        Assert.Equal("373b", p.VidToken);
        Assert.Null(p.Pids); // every PID under the vendor id
    }

    [Fact]
    public void Vxe_BuildQueries_HasFullAndAlternateForA_SingleForB()
    {
        var p = new VxeVendorProtocol();
        Assert.Equal(2, p.BuildQueries(VxeProtocol.UsagePageA, 17, 17).Count);
        Assert.Single(p.BuildQueries(VxeProtocol.UsagePageB, 64, 64));
    }

    [Fact]
    public void Vxe_ParseA_ProducesVendorReading()
    {
        // protocol A full report: id 0x08, cmd 0x04, percent 77 at byte 6, charging, voltage 3900 mV
        var reply = new byte[VxeProtocol.ReportLengthA];
        reply[0] = VxeProtocol.ReportId;
        reply[1] = VxeProtocol.CommandFullReport;
        reply[6] = 77;
        reply[7] = 1;
        reply[8] = 0x0F;
        reply[9] = 0x3C; // 0x0F3C = 3900 mV

        var r = new VxeVendorProtocol().Parse(0, VxeProtocol.UsagePageA, reply);
        Assert.NotNull(r);
        Assert.Equal(77, r!.Value.Percent);
        Assert.True(r.Value.Charging);
        Assert.Equal(3900, r.Value.VoltageMv);
        Assert.Equal(ConnectionType.HidWireless24Ghz, r.Value.Connection);
    }

    [Fact]
    public void Vxe_ParseB_ProducesVendorReading()
    {
        var reply = new byte[VxeProtocol.ReportLengthB];
        reply[1] = 0x72;
        reply[5] = 0x07;
        reply[7] = 42;

        var r = new VxeVendorProtocol().Parse(0, VxeProtocol.UsagePageB, reply);
        Assert.NotNull(r);
        Assert.Equal(42, r!.Value.Percent);
        Assert.False(r.Value.Charging);
    }

    [Fact]
    public void Vxe_Parse_RejectsWrongUsagePageAndGarbage()
    {
        var p = new VxeVendorProtocol();
        Assert.Null(p.Parse(0, 0x1234, new byte[64]));
        Assert.Null(p.Parse(0, VxeProtocol.UsagePageA, [0x09, 0x04])); // wrong report id
        Assert.Null(p.Parse(0, VxeProtocol.UsagePageB, new byte[8]));  // markers absent
    }

    [Fact]
    public void Vxe_FallbackName_UsesPid()
    {
        Assert.Equal("VXE Wireless Mouse (1085)", new VxeVendorProtocol().FallbackName("1085"));
        Assert.Equal("Flydigi Wireless Controller", new FlydigiVendorProtocol().FallbackName("2412"));
    }
}
