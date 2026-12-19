using TrayCharge.Core.Devices;
using Xunit;

namespace TrayCharge.Tests;

public class UPowerDBusTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);

    private static Dictionary<string, object?> BatteryProps(
        uint type = 2, double percentage = 57.5, long state = 3, bool isPresent = true,
        string? vendor = "ACME", string? model = "Mouse Pro", string? serial = "SN123", string? nativePath = null) => new()
    {
        ["Type"] = type,
        ["Percentage"] = percentage,
        ["State"] = state,
        ["IsPresent"] = isPresent,
        ["Vendor"] = vendor,
        ["Model"] = model,
        ["Serial"] = serial,
        ["NativePath"] = nativePath
    };

    [Fact]
    public void Map_SystemBattery_ProducesLaptopDevice()
    {
        var device = UPowerDeviceMapper.Map(BatteryProps(), Now);
        Assert.NotNull(device);
        Assert.Equal(DeviceCategory.Laptop, device.Category);
        Assert.Equal(58, device.BatteryPct); // 57.5 rounds away from zero
        Assert.Equal(ChargingState.Discharging, device.ChargingState);
        Assert.Equal(ConnectionType.System, device.ConnectionType);
        Assert.Equal("ACME Mouse Pro", device.Name);
        Assert.Equal("UPowerDBus", device.Source);
        Assert.True(device.IsConnected);
    }

    [Theory]
    [InlineData(1)]  // LinePower
    [InlineData(3)]  // Ups
    [InlineData(4)]  // MonitorPanel
    [InlineData(6)]  // AppleEmbeddedBatteryi
    public void Map_NonBatteryTypes_ReturnsNull(uint type)
    {
        Assert.Null(UPowerDeviceMapper.Map(BatteryProps(type: type), Now));
    }

    [Fact]
    public void Map_MissingTypeOrPercentage_ReturnsNull()
    {
        var noType = BatteryProps(); noType.Remove("Type");
        Assert.Null(UPowerDeviceMapper.Map(noType, Now));

        var noPct = BatteryProps(); noPct.Remove("Percentage");
        Assert.Null(UPowerDeviceMapper.Map(noPct, Now));
    }

    [Fact]
    public void Map_NotPresentBattery_ReturnsNull()
    {
        Assert.Null(UPowerDeviceMapper.Map(BatteryProps(isPresent: false), Now));
    }

    [Theory]
    [InlineData(2, ChargingState.Charging)]
    [InlineData(6, ChargingState.Charging)] // PendingCharge
    [InlineData(3, ChargingState.Discharging)]
    [InlineData(7, ChargingState.Discharging)] // PendingDischarge
    [InlineData(5, ChargingState.Full)]
    [InlineData(4, ChargingState.Unknown)] // Empty
    [InlineData(1, ChargingState.Unknown)]
    [InlineData(99, ChargingState.Unknown)]
    public void Map_StateCodes(long code, ChargingState expected)
    {
        Assert.Equal(expected, UPowerDeviceMapper.Map(BatteryProps(state: code), Now)!.ChargingState);
    }

    [Theory]
    [InlineData(-5.0, false)]   // negative: rejected
    [InlineData(140.0, true)]   // above 100: clamped
    [InlineData(double.NaN, false)]
    public void Map_OutOfRangePercentage_ClampsOrRejects(double percentage, bool expectClamped)
    {
        var device = UPowerDeviceMapper.Map(BatteryProps(percentage: percentage), Now);
        if (!expectClamped)
            Assert.Null(device);
        else
        {
            Assert.NotNull(device);
            Assert.InRange(device!.BatteryPct!.Value, 0, 100);
        }
    }

    [Fact]
    public void Map_PeripheralWithHidppPath_Is24Ghz()
    {
        var device = UPowerDeviceMapper.Map(
            BatteryProps(type: 5, vendor: "Logitech", model: "G502 X", nativePath: "/sys/devices/pci0000:00/hidpp/2"), Now);
        Assert.NotNull(device);
        Assert.Equal(ConnectionType.HidWireless24Ghz, device.ConnectionType);
    }

    [Fact]
    public void Map_PeripheralGeneric_IsBluetoothWithGuessedCategory()
    {
        var device = UPowerDeviceMapper.Map(
            BatteryProps(type: 5, vendor: null, model: "WH-1000XM5", nativePath: "/org/bluez/hci0/dev_AA"), Now);
        Assert.NotNull(device);
        Assert.Equal(ConnectionType.Bluetooth, device.ConnectionType);
        Assert.Equal(DeviceCategory.Headset, device.Category);
    }

    [Fact]
    public void Map_FallsBackToNativePathName_WhenModelMissing()
    {
        var device = UPowerDeviceMapper.Map(
            BatteryProps(vendor: null, model: null, serial: null, nativePath: "/org/bluez/hci0/dev_BB"), Now);
        Assert.NotNull(device);
        Assert.Equal("/org/bluez/hci0/dev_BB", device.Name);
    }

    [Fact]
    public void Map_StableId_IgnoresUnrelatedPropertyChanges()
    {
        var a = UPowerDeviceMapper.Map(BatteryProps(percentage: 10), Now);
        var b = UPowerDeviceMapper.Map(BatteryProps(percentage: 90, state: 2), Now.AddMinutes(5));
        Assert.NotNull(a);
        Assert.NotNull(b);
        Assert.Equal(a.Id, b.Id);
    }
}

public class WatcherRestartDetectorTests
{
    [Fact]
    public void FirstOwnership_IsNotARestart()
    {
        var d = new WatcherRestartDetector();
        Assert.False(d.Update(true));
        Assert.False(d.Update(true));
    }

    [Fact]
    public void StartupWithoutWatcher_ThenWatcherArrives_IsNotARestart()
    {
        var d = new WatcherRestartDetector();
        Assert.False(d.Update(false));
        Assert.False(d.Update(true)); // app just started late; nothing was unregistered for us
        Assert.False(d.Update(false));
        Assert.True(d.Update(true)); // now this IS a restart
    }

    [Fact]
    public void PanelRestart_FiresExactlyOnce()
    {
        var d = new WatcherRestartDetector();
        Assert.False(d.Update(true));
        Assert.False(d.Update(false));  // panel went away
        Assert.False(d.Update(false));  // still away
        Assert.True(d.Update(true));    // panel is back -> re-export icons
        Assert.False(d.Update(true));  // no double-fire
    }

    [Fact]
    public void Reset_ClearsArmedState()
    {
        var d = new WatcherRestartDetector();
        d.Update(true);
        d.Update(false);
        d.Reset();
        Assert.False(d.Update(true)); // after reset, first sighting is not a restart
    }
}
