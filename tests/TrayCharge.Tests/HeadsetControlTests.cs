using System.Text.Json;
using TrayCharge.Core.Devices;

namespace TrayCharge.Tests;

public sealed class HeadsetControlTests
{
    [Fact]
    public void ParseOutput_MapsSupportedHeadsetsAndSkipsUnavailableDevices()
    {
        const string json = """
            {
              "device_count": 3,
              "devices": [
                {
                  "status": "success",
                  "device": "HyperX Cloud II Wireless",
                  "id_vendor": "0x0951",
                  "id_product": "0x16a4",
                  "battery": { "status": "BATTERY_AVAILABLE", "level": 67 }
                },
                {
                  "status": "success",
                  "device": "Audeze Maxwell",
                  "id_vendor": "0x3329",
                  "id_product": "0x4b19",
                  "battery": { "status": "BATTERY_CHARGING", "level": -1 }
                },
                {
                  "status": "failure",
                  "device": "Sleeping headset",
                  "battery": { "status": "BATTERY_UNAVAILABLE", "level": -1 }
                }
              ]
            }
            """;
        var timestamp = DateTimeOffset.Parse("2026-12-19T12:00:00Z");

        var devices = HeadsetControlProvider.ParseOutput(json, timestamp);

        Assert.Equal(2, devices.Count);
        Assert.Equal("HyperX Cloud II Wireless", devices[0].Name);
        Assert.Equal(DeviceCategory.Headset, devices[0].Category);
        Assert.Equal(67, devices[0].BatteryPct);
        Assert.Equal(ChargingState.Discharging, devices[0].ChargingState);
        Assert.Equal(ConnectionType.UsbHid, devices[0].ConnectionType);
        Assert.Equal(timestamp, devices[0].LastSeen);

        Assert.Equal("Audeze Maxwell", devices[1].Name);
        Assert.Null(devices[1].BatteryPct);
        Assert.Equal(ChargingState.Charging, devices[1].ChargingState);
    }

    [Fact]
    public void ParseOutput_RoundsFractionalBatteryAndIgnoresInvalidValues()
    {
        const string json = """
            {
              "devices": [
                { "device": "Sony INZONE Buds", "battery": { "status": "BATTERY_AVAILABLE", "level": 81.6 } },
                { "device": "Invalid level", "battery": { "status": "BATTERY_AVAILABLE", "level": 101 } },
                { "device": "Unknown state", "battery": { "status": "UNKNOWN", "level": 70 } }
              ]
            }
            """;

        var devices = HeadsetControlProvider.ParseOutput(json, DateTimeOffset.UtcNow);

        var device = Assert.Single(devices);
        Assert.Equal("Sony INZONE Buds", device.Name);
        Assert.Equal(82, device.BatteryPct);
    }

    [Fact]
    public void ParseOutput_RejectsMalformedJson()
    {
        Assert.ThrowsAny<JsonException>(() => HeadsetControlProvider.ParseOutput("{not-json", DateTimeOffset.UtcNow));
    }

    [Theory]
    [InlineData("Xbox Wireless Headset", DeviceCategory.Headset)]
    [InlineData("Flydigi Vader 5 Pro Controller", DeviceCategory.Gamepad)]
    [InlineData("HyperX Cloud III Wireless", DeviceCategory.Headset)]
    [InlineData("Logitech G Pro X Superlight", DeviceCategory.Mouse)]
    [InlineData("Keychron Q1 Max", DeviceCategory.Keyboard)]
    public void GuessCategory_RecognizesMoreCommonVendorNames(string name, DeviceCategory expected)
    {
        Assert.Equal(expected, DeviceFingerprint.GuessCategory(name));
    }
}
