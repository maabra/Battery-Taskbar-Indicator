using TrayCharge.Core.Devices;

namespace TrayCharge.Tests;

public sealed class MchoseProtocolTests
{
    private static readonly MchoseMouseVendorProtocol Mouse = new();
    private static readonly MchoseKeyboardVendorProtocol Keyboard = new();

    /// <summary>
    /// Builds a 65-byte feature reply from the inverted stream (the stream you get after
    /// dropping the first two bytes of the raw reply and XOR-ing the rest with 0xFF),
    /// modelled on marsuyone/mchose-battery-tray's real-device capture of the A7.
    /// </summary>
    private static byte[] MouseReply(byte[] s)
    {
        var rep = new byte[65];
        rep[0] = 0x11; // report id
        rep[1] = 0xF9; // stripped command byte
        for (var i = 0; i < s.Length && i + 2 < rep.Length; i++) rep[i + 2] = (byte)(s[i] ^ 0xFF);
        return rep;
    }

    /// <summary>A plausible A7 inverted stream: VID header, 98 % level, not charging.</summary>
    private static byte[] PlausibleStream(byte level = 0x62, byte statusA = 0x00, byte statusB = 0x00)
        => [0x53, 0x52, 0x70, 0x00, 0x06, 0x05, 0x03, 0x02, 0x09, 0x61, statusA, level, statusB, 0x00, 0x00];

    [Fact]
    public void Mouse_Query_Is65ByteInvertedFeatureReport()
    {
        var q = Assert.Single(Mouse.BuildFeatureQueries(65, "1021"));
        Assert.Equal(65, q.Length); // the full report must be written or the stack rejects it (error 87)
        Assert.Equal(0x11, q[0]);
        Assert.Equal(0xF9, q[1]); // ~0x06 (command 0x0600 inverted)
        Assert.Equal(0xFF, q[2]); // ~0x00
        Assert.All(q[2..], b => Assert.Equal(0xFF, b));
    }

    [Fact]
    public void Mouse_Parse_ReadsLevelAndCharging()
    {
        var reading = Mouse.Parse(0, 0xFF01, MouseReply(PlausibleStream()));
        Assert.NotNull(reading);
        Assert.Equal(98, reading.Value.Percent); // 0x62
        Assert.False(reading.Value.Charging);
        Assert.True(reading.Value.IsSane);
    }

    [Theory]
    [InlineData((byte)1, 10)]
    [InlineData((byte)5, 50)]
    [InlineData((byte)10, 100)] // old firmware: raw 1–10 means 10–100 %
    public void Mouse_Parse_OldFirmwareScaling(byte raw, int expected)
    {
        var reading = Mouse.Parse(0, 0xFF01, MouseReply(PlausibleStream(level: raw)));
        Assert.NotNull(reading);
        Assert.Equal(expected, reading.Value.Percent);
    }

    [Theory]
    [InlineData((byte)0, 0)]
    [InlineData((byte)42, 42)]
    [InlineData((byte)100, 100)] // new firmware: direct percent
    public void Mouse_Parse_NewFirmwareDirectPercent(byte raw, int expected)
    {
        var reading = Mouse.Parse(0, 0xFF01, MouseReply(PlausibleStream(level: raw)));
        Assert.NotNull(reading);
        Assert.Equal(expected, reading.Value.Percent);
    }

    [Theory]
    [InlineData((byte)101)]
    [InlineData((byte)0xFF)]
    public void Mouse_Parse_RejectsImplausibleLevel(byte raw)
    {
        Assert.Null(Mouse.Parse(0, 0xFF01, MouseReply(PlausibleStream(level: raw))));
    }

    [Fact]
    public void Mouse_Parse_RejectsForeignHeader()
    {
        var s = PlausibleStream();
        s[0] = 0x00; // VID header no longer 0x5253 → foreign reply
        Assert.Null(Mouse.Parse(0, 0xFF01, MouseReply(s)));
    }

    [Fact]
    public void Mouse_Parse_RejectsShortOrWrongIdReply()
    {
        Assert.Null(Mouse.Parse(0, 0xFF01, new byte[10]));
        var rep = MouseReply(PlausibleStream());
        rep[0] = 0x12;
        Assert.Null(Mouse.Parse(0, 0xFF01, rep));
    }

    [Theory]
    [InlineData(10)]  // status byte before the level
    [InlineData(12)]  // status byte after the level
    public void Mouse_Parse_ChargingFlagFromAdjacentStatus(int statusIndex)
    {
        var s = PlausibleStream();
        s[statusIndex] = 0x01;
        var reading = Mouse.Parse(0, 0xFF01, MouseReply(s));
        Assert.NotNull(reading);
        Assert.True(reading.Value.Charging);
    }

    [Fact]
    public void Mouse_Metadata()
    {
        Assert.Equal("5253", Mouse.VidToken);
        Assert.True(Mouse.UsesFeatureReports);
        Assert.Equal(3, Mouse.MaxAttempts);
        Assert.True(Mouse.MatchesCollection(0xFF01, 8, 8));
        Assert.False(Mouse.MatchesCollection(0x0001, 8, 8));
        Assert.False(Mouse.MatchesCollection(0xFF02, 8, 65)); // ZOWIE EC-CW lives here
        Assert.Equal("MCHOSE Mouse", Mouse.FallbackName("5253", "1021"));
    }

    [Fact]
    public void Keyboard_Query_Is20ByteCommand()
    {
        var q = Assert.Single(Keyboard.BuildQueries(0xFF02, 20, 20));
        Assert.Equal(20, q.Length);
        Assert.Equal(0x13, q[0]);
        Assert.Equal(0x4A, q[1]);
        Assert.Equal(0x01, q[2]);
        Assert.All(q[3..], b => Assert.Equal(0x00, b));
    }

    [Theory]
    [InlineData((byte)0x34, 52)]  // real capture: 0x34 = 52 %
    [InlineData((byte)0x00, 0)]
    [InlineData((byte)0x64, 100)] // full charge: bytes 3/4/5 all 0x64
    public void Keyboard_Parse_DirectPercent(byte raw, int expected)
    {
        var rep = new byte[] { 0x13, 0x4A, 0x01, 0x00, 0x02, raw, 0x01 };
        var reading = Keyboard.Parse(0, 0xFF02, rep);
        Assert.NotNull(reading);
        Assert.Equal(expected, reading.Value.Percent);
        Assert.False(reading.Value.Charging); // the G87 reply carries no charge flag
    }

    [Theory]
    [InlineData((byte)0x65)] // 101 % is not plausible
    [InlineData((byte)0xFF)]
    public void Keyboard_Parse_RejectsImplausibleLevel(byte raw)
    {
        Assert.Null(Keyboard.Parse(0, 0xFF02, new byte[] { 0x13, 0x4A, 0x01, 0x00, 0x02, raw }));
    }

    [Fact]
    public void Keyboard_Parse_RejectsForeignOrShortReplies()
    {
        Assert.Null(Keyboard.Parse(0, 0xFF02, new byte[] { 0x13, 0x4A, 0x01 })); // too short
        Assert.Null(Keyboard.Parse(0, 0xFF02, new byte[] { 0x14, 0x4A, 0x01, 0x00, 0x02, 0x34 })); // wrong id
        Assert.Null(Keyboard.Parse(0, 0xFF02, new byte[] { 0x13, 0x4B, 0x01, 0x00, 0x02, 0x34 })); // wrong magic
        Assert.Null(Keyboard.Parse(0, 0xFF02, new byte[] { 0x13, 0x4A, 0x01, 0x01, 0x02, 0x34 })); // wrong byte 3
    }

    [Fact]
    public void Keyboard_Metadata()
    {
        Assert.Equal("41e4", Keyboard.VidToken);
        Assert.False(((IVendorBatteryProtocol)Keyboard).UsesFeatureReports); // output-report transact
        Assert.True(Keyboard.MatchesCollection(0xFF02, 20, 20));
        Assert.False(Keyboard.MatchesCollection(0xFF02, 20, 65)); // ZOWIE EC-CW: 65-byte reports
        Assert.False(Keyboard.MatchesCollection(0x0006, 20, 20)); // not the keyboard collection
        Assert.Equal("MCHOSE G87", Keyboard.FallbackName("41e4", "2001"));
    }
}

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

    // ---------- LogitechHidppVendorProtocol ----------

    private static LogitechHidppVendorProtocol NewHidpp() => new();

    private static byte[] LongReply(int slot, byte b4, byte b5 = 0, byte b6 = 0)
        => [0x11, (byte)slot, 0, 0, b4, b5, b6, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];

    [Fact]
    public void Logi_MatchesOnlyUnifyingBoltReceivers()
    {
        var p = NewHidpp();
        Assert.Equal("046d", p.VidToken);
        Assert.True(p.MatchesCollection(0xFF00, 20, 8));
        Assert.False(p.MatchesCollection(0x0001, 64, 64)); // ordinary mouse collection
        Assert.Contains("c52b", p.Pids!);
        Assert.Contains("c548", p.Pids!);
        Assert.DoesNotContain("c54e", p.Pids!); // not a Unifying/Bolt receiver
    }

    [Fact]
    public void Logi_GetFeatureQuery_IsRootFeatureGetForBattery()
    {
        var p = NewHidpp();
        var queries = p.BuildQueries(0xFF00, 20, 8);
        Assert.Equal(LogitechHidppVendorProtocol.SlotCount * 2, queries.Count);

        // Slot 1 getFeature: root 0x0001, fn 0, params = 0x1000, swId 1.
        Assert.Equal([0x10, 0x01, 0x00, 0x01, 0x01, 0x10, 0x00, 0x00], queries[0]);
        // Slot 3 getFeature.
        Assert.Equal([0x10, 0x03, 0x00, 0x01, 0x01, 0x10, 0x00, 0x00], queries[4]);
    }

    [Fact]
    public void Logi_BatteryQuery_UsesRuntimeIndexFromPreviousReply()
    {
        var p = NewHidpp();
        var queries = p.BuildQueries(0xFF00, 20, 8);

        // Before any reply, the runtime index is 0.
        Assert.Equal([0x10, 0x01, 0x00, 0x00, 0x01, 0, 0, 0], queries[1]);

        // getFeature reply assigns runtime index 7 to slot 1.
        Assert.Null(p.Parse(0, 0xFF00, LongReply(1, b4: 7)));

        // The lazily built battery query now carries index 7 for slot 1.
        Assert.Equal([0x10, 0x01, 0x00, 0x07, 0x01, 0, 0, 0], queries[1]);

        // Slot 2's conversation resets to its own reply.
        Assert.Equal([0x10, 0x02, 0x00, 0x01, 0x01, 0x10, 0x00, 0x00], queries[2]);
        p.Parse(2, 0xFF00, LongReply(2, b4: 0)); // unsupported
        Assert.Equal([0x10, 0x02, 0x00, 0x00, 0x01, 0, 0, 0], queries[3]);
    }

    [Fact]
    public void Logi_ParseBattery_DischargingAndCharging()
    {
        var p = NewHidpp();
        p.BuildQueries(0xFF00, 20, 8);
        p.Parse(0, 0xFF00, LongReply(1, b4: 7)); // getFeature -> runtime index 7

        var r = p.Parse(1, 0xFF00, LongReply(1, b4: 42, b5: 40, b6: 0));
        Assert.NotNull(r);
        Assert.Equal(42, r!.Value.Percent);
        Assert.False(r.Value.Charging);

        // status 2 = almost full -> charging.
        r = p.Parse(1, 0xFF00, LongReply(1, b4: 95, b6: 2));
        Assert.True(r!.Value.Charging);

        // status 4 = slow recharge -> charging.
        r = p.Parse(1, 0xFF00, LongReply(1, b4: 50, b6: 4));
        Assert.True(r!.Value.Charging);
    }

    [Fact]
    public void Logi_ParseBattery_FullWithZeroNormalisesTo100()
    {
        var p = NewHidpp();
        p.BuildQueries(0xFF00, 20, 8);
        p.Parse(0, 0xFF00, LongReply(1, b4: 7)); // getFeature -> runtime index 7

        // Known firmware quirk: charge-complete (status 3) with 0 % after a reset.
        var r = p.Parse(1, 0xFF00, LongReply(1, b4: 0, b6: 3));
        Assert.NotNull(r);
        Assert.Equal(100, r!.Value.Percent);
        Assert.True(r.Value.Charging);
    }

    [Fact]
    public void Logi_Parse_RejectsGarbageAndWrongReports()
    {
        var p = NewHidpp();
        p.BuildQueries(0xFF00, 20, 8);

        Assert.Null(p.Parse(1, 0x0001, LongReply(1, b4: 42))); // wrong usage page
        Assert.Null(p.Parse(1, 0xFF00, [0x10, 1, 2, 3, 42])); // echo report, not 0x11
        Assert.Null(p.Parse(1, 0xFF00, LongReply(1, b4: 101))); // > 100 % is not sane
        Assert.Null(p.Parse(0, 0xFF00, LongReply(1, b4: 0))); // getFeature 0 = unsupported, no reading
    }

    [Fact]
    public void Logi_FullConversation_Slot3Answers()
    {
        var p = NewHidpp();
        var queries = p.BuildQueries(0xFF00, 20, 8);

        // Slots 1-2 unsupported (getFeature -> 0), slot 3 has a battery at 77 %.
        Assert.Null(p.Parse(0, 0xFF00, LongReply(1, b4: 0)));
        Assert.Null(p.Parse(1, 0xFF00, LongReply(1, b4: 0)));
        Assert.Null(p.Parse(2, 0xFF00, LongReply(2, b4: 0)));
        Assert.Null(p.Parse(3, 0xFF00, LongReply(2, b4: 0)));
        Assert.Null(p.Parse(4, 0xFF00, LongReply(3, b4: 3))); // runtime index 3
        var r = p.Parse(5, 0xFF00, LongReply(3, b4: 77, b6: 0));
        Assert.NotNull(r);
        Assert.Equal(77, r!.Value.Percent);
        Assert.Equal(ConnectionType.HidWireless24Ghz, r.Value.Connection);
        Assert.Equal("Logitech Wireless Device (C52B)", p.FallbackName("046d", "c52b"));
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
        Assert.Equal("VXE Wireless Mouse (1085)", new VxeVendorProtocol().FallbackName("373b", "1085"));
        Assert.Equal("Flydigi Wireless Controller", new FlydigiVendorProtocol().FallbackName("04b4", "2412"));
    }
}

/// <summary>
/// Wave-1 ports from krisgfx9/Wireless-Device-Battery-Monitor: Fantech Raigor (multi-frame
/// status page), Sony PlayStation gamepads (passive input reports) and Switch Pro (passive).
/// </summary>
public sealed class PortedProtocolTests
{
    // ---------- RaigorVendorProtocol ----------

    [Fact]
    public void Raigor_Query_IsStatusPageRequest()
    {
        var q = new RaigorVendorProtocol().BuildQueries(0xFFB5, 8, 8);
        Assert.Single(q);
        Assert.Equal([0xB5, 0x05, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00], q[0]);
    }

    [Fact]
    public void Raigor_MatchesOnlyVendorCollection()
    {
        var p = new RaigorVendorProtocol();
        Assert.True(p.MatchesCollection(0xFFB5, 8, 8));
        Assert.False(p.MatchesCollection(0x0001, 8, 8));
        Assert.False(p.MatchesCollection(0xFFB5, 64, 64));
    }

    [Fact]
    public void Raigor_ParsesStatusChunk94()
    {
        // [B5 05 94 04 id3 state 40] -> chunk 0x94 carries the percent in byte 6 (verified live: 64%).
        var r = new RaigorVendorProtocol().Parse(0, 0xFFB5, [0xB5, 0x05, 0x94, 0x04, 0x35, 0x09, 0x40, 0x00]);
        Assert.NotNull(r);
        Assert.Equal(64, r!.Value.Percent);
        Assert.False(r.Value.Charging);
    }

    [Fact]
    public void Raigor_ParsesHeartbeatFrame()
    {
        var r = new RaigorVendorProtocol().Parse(0, 0xFFB5, [0xB5, 0x67, 0x01, 0x02, 0x03, 0x04, 0x09, 0x28]);
        Assert.NotNull(r);
        Assert.Equal(40, r!.Value.Percent);
    }

    [Theory]
    [InlineData(0xB5, 0x05, 0x94, 0x04, 0, 0, 0x65, 0)]  // percent > 100
    [InlineData(0xB5, 0x05, 0x93, 0x04, 0, 0, 0x40, 0)]  // wrong chunk
    [InlineData(0xB5, 0x06, 0x00, 0x00, 0, 0, 0x00, 0)]  // wrong frame type
    [InlineData(0xA5, 0x05, 0x94, 0x04, 0, 0, 0x40, 0)]  // wrong prefix
    public void Raigor_RejectsGarbage(byte b0, byte b1, byte b2, byte b3, byte b4, byte b5, byte b6, byte b7)
    {
        Assert.Null(new RaigorVendorProtocol().Parse(0, 0xFFB5, [b0, b1, b2, b3, b4, b5, b6, b7]));
    }

    // ---------- PlayStationVendorProtocol ----------

    private static PlayStationVendorProtocol PS() => new();

    [Fact]
    public void Ps_MatchesGamepadCollectionOnly()
    {
        var p = PS();
        Assert.True(p.MatchesCollection(0x01, 64, 64));
        Assert.False(p.MatchesCollection(0xFFD5, 64, 64));
        Assert.True(p.Pids!.Contains("05c4"));
        Assert.True(p.Pids!.Contains("0df2"));
    }

    [Fact]
    public void Ps_Ds4UsbCableReadsBattery()
    {
        var r = new byte[64];
        r[0] = 0x01;
        r[30] = 0x15; // level 5, cable bit set
        var reading = PS().ParsePassive(r, 64, "05c4");
        Assert.NotNull(reading);
        Assert.Equal(50, reading!.Value.Percent);
        Assert.True(reading.Value.Charging);
        Assert.Equal(ConnectionType.UsbWired, reading.Value.Connection);
        Assert.Equal("DualShock 4", reading.Value.Model);
    }

    [Fact]
    public void Ps_Ds4UsbWithoutCableIsUnknown()
    {
        // Emulated DS4 over a third-party dongle leaves the byte at 0: level must stay unknown.
        var r = new byte[64];
        r[0] = 0x01;
        r[30] = 0x05; // level 5 but no cable bit
        Assert.Null(PS().ParsePassive(r, 64, "05c4"));
    }

    [Fact]
    public void Ps_Ds4BluetoothFullReport()
    {
        var r = new byte[78];
        r[0] = 0x11;
        r[32] = 0x06; // level 6, wireless
        var reading = PS().ParsePassive(r, 78, "05c4");
        Assert.NotNull(reading);
        Assert.Equal(65, reading!.Value.Percent);
        Assert.False(reading.Value.Charging);
        Assert.Equal(ConnectionType.Bluetooth, reading.Value.Connection);
    }

    [Fact]
    public void Ps_Ds4BluetoothReducedReportHasNoBattery()
    {
        var r = new byte[78];
        r[0] = 0x01;
        Assert.Null(PS().ParsePassive(r, 78, "05c4"));
    }

    [Fact]
    public void Ps_AdapterWithoutControllerIsNull()
    {
        var r = new byte[64];
        r[0] = 0x01;
        r[30] = 0x00;
        Assert.Null(PS().ParsePassive(r, 64, "0ba0"));
    }

    [Fact]
    public void Ps_DualSenseUsb()
    {
        var r = new byte[64];
        r[0] = 0x01;
        r[53] = 0x16; // level 6, state 1 (charging)
        var reading = PS().ParsePassive(r, 64, "0ce6");
        Assert.NotNull(reading);
        Assert.Equal(65, reading!.Value.Percent);
        Assert.True(reading.Value.Charging);
        Assert.Equal("DualSense", reading.Value.Model);
    }

    [Fact]
    public void Ps_DualSenseState2IsFullAndCharging()
    {
        var r = new byte[64];
        r[0] = 0x31;
        r[54] = 0x27; // level 7, state 2
        var reading = PS().ParsePassive(r, 64, "0df2");
        Assert.NotNull(reading);
        Assert.Equal(100, reading!.Value.Percent);
        Assert.True(reading.Value.Charging);
        Assert.Equal("DualSense Edge", reading.Value.Model);
    }

    // ---------- SwitchProVendorProtocol ----------

    [Fact]
    public void SwitchPro_ParsesFullReportLevels()
    {
        var p = new SwitchProVendorProtocol();
        var r = new byte[13];
        r[0] = 0x30;

        r[2] = 0x20; // level 1, charging bit clear
        var reading = p.ParsePassive(r, 13, "2009");
        Assert.NotNull(reading);
        Assert.Equal(25, reading!.Value.Percent);
        Assert.False(reading.Value.Charging);

        r[2] = 0x30; // level 1 + charging bit
        reading = p.ParsePassive(r, 13, "2009");
        Assert.NotNull(reading);
        Assert.Equal(25, reading!.Value.Percent);
        Assert.True(reading.Value.Charging);

        r[2] = 0x50; // level 2 + charging bit
        reading = p.ParsePassive(r, 13, "2009");
        Assert.NotNull(reading);
        Assert.Equal(50, reading!.Value.Percent);
        Assert.True(reading.Value.Charging);

        r[2] = 0xA0; // level 5 (out of range)
        Assert.Null(p.ParsePassive(r, 13, "2009"));

        r[0] = 0x01; // wrong report id
        r[2] = 0x30;
        Assert.Null(p.ParsePassive(r, 13, "2009"));
    }

    [Fact]
    public void SwitchPro_MatchesLargeGamepadCollection()
    {
        var p = new SwitchProVendorProtocol();
        Assert.True(p.MatchesCollection(0x01, 64, 64));
        Assert.False(p.MatchesCollection(0x01, 8, 8));
        Assert.True(p.IsPassive);
    }

    // ---------- LamzuVendorProtocol ----------

    [Fact]
    public void Lamzu_QueryLayout_MatchesAuroraDriver()
    {
        var p = new LamzuVendorProtocol();
        var q = p.BuildFeatureQueries(65, "001c");
        Assert.Single(q);
        Assert.Equal(65, q[0].Length);
        Assert.Equal(0x02, q[0][3]);
        Assert.Equal(0x02, q[0][4]);
        Assert.Equal(0x83, q[0][6]);
        Assert.Equal(100, p.FeatureReadDelayMs);
        Assert.True(p.UsesFeatureReports);
        Assert.Equal("373e", p.VidToken);
        Assert.Contains("37b0", p.VidTokens!);
    }

    [Fact]
    public void Lamzu_ParsesNumberedReply()
    {
        // [0]=report id 0, [1]=0xA1, [4]=0x02, [6]=0x83, [7]=charging, [8]=percent
        var p = new LamzuVendorProtocol();
        var r = new byte[10];
        r[1] = 0xA1; r[4] = 0x02; r[6] = 0x83; r[7] = 1; r[8] = 76;
        var reading = p.Parse(0, 0x0001, r);
        Assert.NotNull(reading);
        Assert.Equal(76, reading!.Value.Percent);
        Assert.True(reading.Value.Charging);
        Assert.True(reading.Value.PercentKnown);
    }

    [Fact]
    public void Lamzu_ParsesUnnumberedReply()
    {
        // Same payload without the leading report-id byte: [0]=0xA1, [3]=0x02, [5]=0x83, [6]=chg, [7]=pct
        // (real feature buffers are the full 65 bytes, so the >=10 guard never trips in practice)
        var p = new LamzuVendorProtocol();
        var r = new byte[10];
        r[0] = 0xA1; r[3] = 0x02; r[5] = 0x83; r[6] = 0; r[7] = 100;
        var reading = p.Parse(0, 0x0001, r);
        Assert.NotNull(reading);
        Assert.Equal(100, reading!.Value.Percent);
        Assert.False(reading.Value.Charging);
    }

    [Fact]
    public void Lamzu_RejectsImplausibleAndForeignReplies()
    {
        var p = new LamzuVendorProtocol();

        var r = new byte[10];
        r[1] = 0xA1; r[4] = 0x02; r[6] = 0x83; r[7] = 0; r[8] = 101; // pct > 100
        Assert.Null(p.Parse(0, 0x0001, r));

        r[8] = 50; r[6] = 0x99; // wrong tag at the position the numbered layout checks
        Assert.Null(p.Parse(0, 0x0001, r));

        Assert.Null(p.Parse(0, 0x0001, new byte[9])); // too short
    }

    [Fact]
    public void Lamzu_ZeroPercentFromDongleIsNotALevel()
    {
        var p = new LamzuVendorProtocol();
        var r = new byte[10];
        r[1] = 0xA1; r[4] = 0x02; r[6] = 0x83; r[7] = 0; r[8] = 0; // unlinked mouse
        var reading = p.Parse(0, 0x0001, r);
        Assert.NotNull(reading);
        Assert.False(reading!.Value.PercentKnown);
    }

    [Fact]
    public void Lamzu_ModelNamesAndCableDetection()
    {
        var p = new LamzuVendorProtocol();
        Assert.Equal("LAMZU Maya X", p.FallbackName("373e", "001c"));
        Assert.Equal("LAMZU Tachi Lite", p.FallbackName("37b0", "001c")); // same pid, other vid
        Assert.Equal("LAMZU Orcus", p.FallbackName("37b0", "0042"));
        Assert.Equal("LAMZU wireless mouse", p.FallbackName("37b0", "9999"));

        Assert.Equal(ConnectionType.UsbHid, p.ConnectionFor("0005")); // wired variant
        Assert.Equal(ConnectionType.HidWireless24Ghz, p.ConnectionFor("0003")); // dongle-only pid
    }

    // ---------- VgnZhouVendorProtocol ----------

    [Fact]
    public void Vgn_QueryIsReadOnlyBatteryRequest()
    {
        var p = new VgnZhouVendorProtocol();
        var q = p.BuildQueries(0x000C, 32, 64);
        Assert.Single(q);
        Assert.Equal(64, q[0].Length);
        Assert.Equal(0x55, q[0][0]);
        Assert.Equal(0x65, q[0][1]);
        Assert.Equal(0x01, q[0][2]);
        Assert.All(q[0][3..], b => Assert.Equal(0, b)); // rest zero
        Assert.Equal(300, p.ReadRetryDeadlineMs);
    }

    [Fact]
    public void Vgn_ParsesNumberedAndUnnumberedReplies()
    {
        var p = new VgnZhouVendorProtocol();

        var numbered = new byte[] { 0x55, 0x65, 42, 0, 0 };
        var reading = p.Parse(0, 0x000C, numbered);
        Assert.NotNull(reading);
        Assert.Equal(42, reading!.Value.Percent);
        Assert.False(reading.Value.Charging); // no charging bit known for this dongle

        var unnumbered = new byte[] { 0x65, 7, 0 };
        reading = p.Parse(0, 0x000C, unnumbered);
        Assert.NotNull(reading);
        Assert.Equal(7, reading!.Value.Percent);
    }

    [Fact]
    public void Vgn_RejectsImpostorReplies()
    {
        var p = new VgnZhouVendorProtocol();
        Assert.Null(p.Parse(0, 0x000C, new byte[] { 0x55, 0x66, 50 })); // wrong command
        Assert.Null(p.Parse(0, 0x000C, new byte[] { 0x55, 0x65, 101 })); // pct > 100
        Assert.Null(p.Parse(0, 0x000C, new byte[] { 0x01, 0x02 })); // unrelated report
    }

    [Fact]
    public void Vgn_MatchesZhouControlCollectionOnly()
    {
        var p = new VgnZhouVendorProtocol();
        Assert.True(p.MatchesCollection(0x000C, 32, 64));
        Assert.False(p.MatchesCollection(0x0001, 64, 64)); // regular mouse collection
        Assert.False(p.MatchesCollection(0x000C, 2, 64)); // too small
        Assert.Equal("10bb", p.Pids!.Single().ToLowerInvariant());
    }

    // ---------- ZOWIE (VID 04a5): EC-CW series + DW/U2 split-channel ----------

    [Fact]
    public void Zowie_Percent_AnchorsAndInterpolation()
    {
        Assert.Equal(100, ZowieDischarge.Percent(4300)); // above the top anchor
        Assert.Equal(100, ZowieDischarge.Percent(4200));
        Assert.Equal(87, ZowieDischarge.Percent(4100)); // midway 4200/100 .. 4000/75
        Assert.Equal(75, ZowieDischarge.Percent(4000));
        Assert.Equal(50, ZowieDischarge.Percent(3890)); // LED threshold anchor
        Assert.Equal(37, ZowieDischarge.Percent(3825)); // 25 + 25*65/130 between 3890/50 and 3760/25
        Assert.Equal(25, ZowieDischarge.Percent(3760));
        Assert.Equal(10, ZowieDischarge.Percent(3680));
        Assert.Equal(0, ZowieDischarge.Percent(3500));
        Assert.Equal(0, ZowieDischarge.Percent(3400)); // below the bottom anchor
    }

    [Fact]
    public void ZowieEcCw_QueryAndCollection()
    {
        var p = new ZowieEcCwVendorProtocol();
        Assert.Equal([0x00, 0xA5, 0x03], p.BuildQueries(0xFF02, 64, 65)[0]); // unnumbered [00 A5 03]
        Assert.True(p.MatchesCollection(0xFF02, 64, 65));
        Assert.True(p.MatchesCollection(0x00FF, 64, 65)); // Enhanced Receiver declares page 00FF
        Assert.False(p.MatchesCollection(0x0001, 64, 65)); // regular mouse collection
        Assert.False(p.MatchesCollection(0xFF03, 16, 16)); // that is the DW command collection
        Assert.Equal(["8005", "8006"], p.Pids!.OrderBy(x => x));
        Assert.Equal("04a5", p.VidToken);
    }

    [Fact]
    public void ZowieEcCw_ParsesWirelessReply()
    {
        var p = new ZowieEcCwVendorProtocol();
        // 3890 mV = 0x0F32 → lo 0x32, hi 0x0F; percent byte 50
        var vr = p.Parse(0, 0xFF02, new byte[] { 0x32, 0x0F, 50, 0, 0, 0 }, "8006");
        Assert.NotNull(vr);
        Assert.Equal(3890, vr!.Value.VoltageMv);
        Assert.Equal(50, vr.Value.Percent);
        Assert.False(vr.Value.Charging);
        Assert.Equal(ConnectionType.HidWireless24Ghz, vr.Value.Connection);
        Assert.True(vr.Value.IsSane);
    }

    [Fact]
    public void ZowieEcCw_CablePid_Charges()
    {
        var p = new ZowieEcCwVendorProtocol();
        var vr = p.Parse(0, 0xFF02, new byte[] { 0x50, 0x0F, 80 }, "8005"); // 3920 mV, on the cable
        Assert.NotNull(vr);
        Assert.True(vr!.Value.Charging);
        Assert.Equal(80, vr.Value.Percent);
        Assert.Equal(ConnectionType.UsbHid, vr.Value.Connection);
        Assert.Equal(ConnectionType.UsbHid, p.ConnectionFor("8005"));
        Assert.Equal(ConnectionType.HidWireless24Ghz, p.ConnectionFor("8006"));
    }

    [Fact]
    public void ZowieEcCw_ImpliedPercentWhenByteIsZero()
    {
        var p = new ZowieEcCwVendorProtocol();
        var vr = p.Parse(0, 0xFF02, new byte[] { 0x08, 0x0F, 0 }, "8006"); // 3848 mV, percent byte 0
        Assert.NotNull(vr);
        Assert.Equal(3848, vr!.Value.VoltageMv);
        Assert.Equal(ZowieDischarge.Percent(3848), vr.Value.Percent);
    }

    [Fact]
    public void ZowieEcCw_RejectsForeignAndImplausible()
    {
        var p = new ZowieEcCwVendorProtocol();
        Assert.Null(p.Parse(0, 0xFF02, new byte[] { 0xB7, 0x0B, 50 }, "8006")); // 2999 mV
        Assert.Null(p.Parse(0, 0xFF02, new byte[] { 0x95, 0x11, 50 }, "8006")); // 4501 mV
        Assert.Null(p.Parse(0, 0xFF02, new byte[] { 0x01, 0x02 }, "8006")); // too short
        var unlinked = p.Parse(0, 0xFF02, new byte[] { 0x00, 0x00, 0x00 }, "8006");
        Assert.NotNull(unlinked);
        Assert.False(unlinked!.Value.PercentKnown); // mV = 0 means the mouse is not linked
    }

    [Fact]
    public void ZowieDw_CollectionsAndQuery()
    {
        var p = new ZowieDwVendorProtocol();
        Assert.True(p.UsesSplitChannels);
        Assert.Equal(1500, p.SplitReadDeadlineMs);
        Assert.True(p.MatchesCollection(0xFF03, 16, 16)); // command collection
        Assert.False(p.MatchesCollection(0xFF04, 16, 16)); // that is the reply collection
        Assert.True(p.MatchesReplyCollection(0xFF04, 16, 16));
        Assert.False(p.MatchesReplyCollection(0xFF03, 16, 16));
        Assert.Equal([0x08, 0xB4, 0x15], p.BuildQueries(0xFF03, 16, 16)[0]);
        Assert.Null(p.Pids); // acts on any ZOWIE pid exposing the DW collections
        Assert.Equal("04a5", p.VidToken);
    }

    [Fact]
    public void ZowieDw_ParsesReplyAndNames()
    {
        var p = new ZowieDwVendorProtocol();
        // mV = ([1] * 256 + [2]) * 10; 0x0185 = 389 → 3890 mV → 50 %
        var vr = p.Parse(0, 0xFF03, new byte[] { 0x09, 0x01, 0x85, 0x00, 0xC8 }, "800a");
        Assert.NotNull(vr);
        Assert.Equal(3890, vr!.Value.VoltageMv);
        Assert.Equal(50, vr.Value.Percent);
        Assert.False(vr.Value.Charging); // over the radio, fresh trend at 3890 mV (< 4250)
        Assert.Equal(ConnectionType.HidWireless24Ghz, vr.Value.Connection);

        Assert.Null(p.Parse(0, 0xFF03, new byte[] { 0x09, 0xE6, 0x85, 0x00, 0xC8 }, "800a")); // error frame
        Assert.Null(p.Parse(0, 0xFF03, new byte[] { 0x09, 0x01, 0x85, 0x00, 0xC9 }, "800a")); // wrong marker
        Assert.Null(p.Parse(0, 0xFF03, new byte[] { 0x08, 0x01, 0x85, 0x00, 0xC8 }, "800a")); // wrong report id
        Assert.Null(p.Parse(0, 0xFF03, new byte[] { 0x09, 0x01 }, "800a")); // too short

        var unlinked = p.Parse(0, 0xFF03, new byte[] { 0x09, 0x00, 0x00, 0x00, 0xC8 }, "800a");
        Assert.NotNull(unlinked);
        Assert.False(unlinked!.Value.PercentKnown);

        Assert.Equal("ZOWIE U2", p.NameFor("BenQ ZOWIE Gaming Mouse", "04a5", "8008"));
        Assert.Equal("ZOWIE DW mouse", p.NameFor("ZOWIE Receiver", "04a5", "800a"));
        Assert.Equal("ZOWIE DW mouse", p.NameFor("", "04a5", "800a"));
        Assert.Null(p.NameFor("ZOWIE U2-DW", "04a5", "800a")); // keep a good product string
    }

    [Fact]
    public void ZowieDw_CablePid_ChargesImmediately()
    {
        var p = new ZowieDwVendorProtocol();
        var vr = p.Parse(0, 0xFF03, new byte[] { 0x09, 0x01, 0x85, 0x00, 0xC8 }, "1234"); // non-receiver pid = cable
        Assert.NotNull(vr);
        Assert.True(vr!.Value.Charging);
        Assert.Equal(ConnectionType.UsbHid, vr.Value.Connection);
    }

    [Fact]
    public void ZowieDw_ChargeTrend_InferredFromVoltage()
    {
        static byte[] Frame(int mv)
        {
            var raw = mv / 10;
            return [0x09, (byte)(raw >> 8), (byte)(raw & 0xFF), 0x00, 0xC8];
        }

        var p = new ZowieDwVendorProtocol();
        Assert.False(p.Parse(0, 0xFF03, Frame(3700), "800a")!.Value.Charging); // resting voltage, fresh trend
        Assert.True(p.Parse(0, 0xFF03, Frame(3760), "800a")!.Value.Charging); // +60 mV over the trough → on the dock
        Assert.False(p.Parse(0, 0xFF03, Frame(3735), "800a")!.Value.Charging); // −25 mV off the peak → came off

        var fresh = new ZowieDwVendorProtocol();
        Assert.True(fresh.Parse(0, 0xFF03, Frame(4260), "800a")!.Value.Charging); // a first reading above ~4.25 V means charging
        Assert.False(fresh.Parse(0, 0xFF03, Frame(4230), "800a")!.Value.Charging); // −30 mV off the peak → off the dock
    }
}
