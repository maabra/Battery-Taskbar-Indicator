using TrayCharge.Core.Devices;

namespace TrayCharge.Tests;

public sealed class MacProviderTests
{
    [Fact]
    public void ParseIoRegOutput_GroupsPropertiesRegardlessOfOrderAndDeduplicates()
    {
        const string output = """
            +-o Logitech HID Device <class IOHIDDevice>
              {
                "BatteryPercent" = 84
                "Product" = "Logitech MX Master 3S"
              }
            +-o Logitech HID Device <class IOHIDDevice>
              {
                "Product" = "Logitech MX Master 3S"
                "BatteryPercent" = 84
              }
            +-o Controller <class IOHIDDevice>
              {
                "BatteryPercent" = 0
                "Product" = "Flydigi Vader 5 Pro Controller"
              }
            """;
        var timestamp = DateTimeOffset.Parse("2026-12-19T12:00:00Z");

        var devices = MacIoRegProvider.ParseIoRegOutput(output, timestamp);

        Assert.Equal(2, devices.Count);
        Assert.Equal("Logitech MX Master 3S", devices[0].Name);
        Assert.Equal(DeviceCategory.Mouse, devices[0].Category);
        Assert.Equal(84, devices[0].BatteryPct);
        Assert.Equal(timestamp, devices[0].LastSeen);
        Assert.Equal("Flydigi Vader 5 Pro Controller", devices[1].Name);
        Assert.Equal(DeviceCategory.Gamepad, devices[1].Category);
        Assert.Equal(0, devices[1].BatteryPct);
    }

    [Theory]
    [InlineData("Now drawing from 'Battery Power'\n -InternalBattery-0 (id=123) 67%; discharging; 3:10 remaining present: true", 67, ChargingState.Discharging)]
    [InlineData("Now drawing from 'AC Power'\n -InternalBattery-0 (id=123) 100%; charged; 0:00 remaining present: true", 100, ChargingState.Full)]
    [InlineData("Now drawing from 'AC Power'\n -InternalBattery-0 (id=123) 24%; charging; 0:40 remaining present: true", 24, ChargingState.Charging)]
    public void ParsePmsetOutput_MapsHostBatteryState(string output, int percentage, ChargingState state)
    {
        var timestamp = DateTimeOffset.Parse("2026-12-19T12:00:00Z");

        var device = MacIoRegProvider.ParsePmsetOutput(output, timestamp);

        Assert.NotNull(device);
        Assert.Equal(DeviceCategory.Laptop, device.Category);
        Assert.Equal(percentage, device.BatteryPct);
        Assert.Equal(state, device.ChargingState);
        Assert.Equal(timestamp, device.LastSeen);
    }

    [Fact]
    public void ParsePmsetOutput_ReturnsNullWhenHostHasNoBattery()
    {
        Assert.Null(MacIoRegProvider.ParsePmsetOutput("Now drawing from 'AC Power'", DateTimeOffset.UtcNow));
    }
}
