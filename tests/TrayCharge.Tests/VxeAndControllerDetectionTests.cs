using TrayCharge.Core.Devices;

namespace TrayCharge.Tests;

/// <summary>
/// Coverage for the ATK/VXE raw-HID battery protocol helpers and the
/// DeviceManager merge rules that keep third-party controllers
/// (e.g. FlyDigit) visible even when battery data is missing.
/// </summary>
public sealed class VxeAndControllerDetectionTests
{
    private sealed class FakeProvider(string name, Func<IReadOnlyList<Device>> produce) : IDeviceProvider
    {
        public string Name => name;
        public bool IsSupported => true;
#pragma warning disable CS0067
        public event Action? HotplugHint;
#pragma warning restore CS0067
        public Task<IReadOnlyList<Device>> PollAsync(CancellationToken ct) => Task.FromResult(produce());
        public void Reset() { }
    }

    private static Device Pad(string id, string name, int? pct) => new()
    {
        Id = id,
        Name = name,
        Category = DeviceCategory.Gamepad,
        BatteryPct = pct,
        ChargingState = pct is null ? ChargingState.Unknown : ChargingState.Discharging,
        Source = "Fake"
    };

    // ---------- VxeProtocol: request building ----------

    [Theory]
    [InlineData(0x04, 0x49)]
    [InlineData(0x17, 0x36)]
    public void BuildRequestA_Checksum(byte cmd, byte expectedChecksum)
    {
        var req = VxeProtocol.BuildRequestA(cmd);
        Assert.Equal(17, req.Length);
        Assert.Equal(0x08, req[0]);
        Assert.Equal(cmd, req[1]);
        Assert.Equal(expectedChecksum, req[16]);
        Assert.All(req.Skip(2).Take(14), b => Assert.Equal(0, b));
    }

    [Fact]
    public void BuildRequestB_KnownPrefix()
    {
        var req = VxeProtocol.BuildRequestB();
        Assert.Equal(64, req.Length);
        Assert.Equal([0x08, 0x7D, 0x72, 0x02, 0x00, 0x01, 0x07, 0x01], req.Take(8).ToArray());
        Assert.All(req.Skip(8), b => Assert.Equal(0, b));
    }

    // ---------- VxeProtocol: response parsing ----------

    [Fact]
    public void ParseResponseA_DocumentedExample_95Percent_NotCharging()
    {
        // Verbatim reply from the protocol documentation: 95%, unplugged, 4096 mV.
        byte[] reply = [0x08, 0x04, 0x00, 0x00, 0x00, 0x02, 0x5F, 0x00, 0x10, 0x00,
                        0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xD8];
        var reading = VxeProtocol.ParseResponseA(reply, VxeProtocol.CommandFullReport);
        Assert.NotNull(reading);
        Assert.Equal(95, reading!.Value.Percent);
        Assert.False(reading.Value.Charging);
        Assert.Equal(4096, reading.Value.VoltageMv);
        Assert.True(reading.Value.IsSane);
    }

    [Fact]
    public void ParseResponseA_ChargingFlag_AndVoltage()
    {
        byte[] reply = new byte[17];
        reply[0] = 0x08;
        reply[1] = 0x04;
        reply[6] = 42;
        reply[7] = 0x01; // charging
        reply[8] = 0x11;
        reply[9] = 0x00; // 0x1100 = 4352 mV
        var reading = VxeProtocol.ParseResponseA(reply, VxeProtocol.CommandFullReport);
        Assert.NotNull(reading);
        Assert.Equal(42, reading!.Value.Percent);
        Assert.True(reading.Value.Charging);
        Assert.Equal(4352, reading.Value.VoltageMv);
    }

    [Theory]
    [InlineData(50, 100)]  // 50 * 2 capped at 100
    [InlineData(30, 60)]
    public void ParseResponseA_AlternateCommand_DoublesRawValue(byte raw, int expected)
    {
        byte[] reply = new byte[17];
        reply[0] = 0x08;
        reply[1] = 0x17;
        reply[5] = raw;
        var reading = VxeProtocol.ParseResponseA(reply, VxeProtocol.CommandAlternate);
        Assert.NotNull(reading);
        Assert.Equal(expected, reading!.Value.Percent);
        Assert.Null(reading.Value.VoltageMv);
    }

    [Fact]
    public void ParseResponseA_RejectsGarbage()
    {
        Assert.Null(VxeProtocol.ParseResponseA([], VxeProtocol.CommandFullReport));
        Assert.Null(VxeProtocol.ParseResponseA([0x09, 0x04], VxeProtocol.CommandFullReport)); // wrong report id
        Assert.Null(VxeProtocol.ParseResponseA([0x08, 0x04, 0, 0, 0], VxeProtocol.CommandFullReport)); // too short

        var tooHigh = new byte[17];
        tooHigh[0] = 0x08;
        tooHigh[6] = 150;
        Assert.Null(VxeProtocol.ParseResponseA(tooHigh, VxeProtocol.CommandFullReport));

        Assert.Null(VxeProtocol.ParseResponseA(new byte[17], 0x99)); // unknown command
    }

    [Fact]
    public void ParseResponseB_Valid_AndInvalid()
    {
        byte[] valid = new byte[64];
        valid[0] = 0x08;
        valid[1] = 0x72;
        valid[5] = 0x07;
        valid[7] = 77;
        Assert.Equal(77, VxeProtocol.ParseResponseB(valid));

        valid[5] = 0x06;
        Assert.Null(VxeProtocol.ParseResponseB(valid)); // wrong marker byte

        valid[5] = 0x07;
        valid[7] = 150;
        Assert.Null(VxeProtocol.ParseResponseB(valid)); // implausible percent

        Assert.Null(VxeProtocol.ParseResponseB([0x08, 0x72])); // too short
    }

    // ---------- DeviceManager merge rules ----------

    [Fact]
    public async Task Merge_CrossProviderDuplicate_PrefersBatteryReading_KeepsFirstId()
    {
        // Simulates a FlyDigit pad: XInput slot has no battery info, while the
        // raw Gaming.Input provider sees the same pad with a battery report.
        var noBattery = new FakeProvider("XInput", () => [Pad("id-slot0", "FlyDigit Vader 3", null)]);
        var withBattery = new FakeProvider("RawGameController", () => [Pad("id-vidpid", "FlyDigit Vader 3", 63)]);

        using var mgr = new DeviceManager([noBattery, withBattery], new DiagnosticsLog(), clock: () => DateTimeOffset.UtcNow);
        await mgr.PollAllOnceAsync();

        var devices = mgr.GetDevices();
        var pad = Assert.Single(devices);
        Assert.Equal("id-slot0", pad.Id);          // settings stability: first Id wins
        Assert.Equal(63, pad.BatteryPct);           // but battery data from the better source
        Assert.Equal(ChargingState.Discharging, pad.ChargingState);
    }

    [Fact]
    public async Task Merge_CrossProviderDuplicate_KeepsExistingBatteryWhenSecondHasNone()
    {
        var withBattery = new FakeProvider("RawGameController", () => [Pad("id-a", "FlyDigit Vader 3", 63)]);
        var noBattery = new FakeProvider("XInput", () => [Pad("id-b", "FlyDigit Vader 3", null)]);

        using var mgr = new DeviceManager([withBattery, noBattery], new DiagnosticsLog(), clock: () => DateTimeOffset.UtcNow);
        await mgr.PollAllOnceAsync();

        var pad = Assert.Single(mgr.GetDevices());
        Assert.Equal("id-a", pad.Id);
        Assert.Equal(63, pad.BatteryPct);
    }

    [Fact]
    public async Task Merge_SameProviderTwoIdenticalPads_KeepsBoth()
    {
        // Two identical FlyDigit pads on one provider must not collapse into one.
        var provider = new FakeProvider("RawGameController", () =>
        [
            Pad("id-1", "FlyDigit Vader 3", 63),
            Pad("id-2", "FlyDigit Vader 3", 40)
        ]);

        using var mgr = new DeviceManager([provider], new DiagnosticsLog(), clock: () => DateTimeOffset.UtcNow);
        await mgr.PollAllOnceAsync();

        var pads = mgr.GetDevices();
        Assert.Equal(2, pads.Count);
        Assert.Contains(pads, p => p.BatteryPct == 63);
        Assert.Contains(pads, p => p.BatteryPct == 40);
    }

    [Fact]
    public async Task Merge_ControllerWithoutBatteryReport_StillVisible()
    {
        // The core FlyDigit fix: a pad with unknown battery must still appear.
        var provider = new FakeProvider("RawGameController", () => [Pad("id-x", "FlyDigit Dedi", null)]);

        using var mgr = new DeviceManager([provider], new DiagnosticsLog(), clock: () => DateTimeOffset.UtcNow);
        await mgr.PollAllOnceAsync();

        var pad = Assert.Single(mgr.GetDevices());
        Assert.Null(pad.BatteryPct);
        Assert.Equal(ChargingState.Unknown, pad.ChargingState);
        Assert.True(pad.IsConnected);
    }
}
