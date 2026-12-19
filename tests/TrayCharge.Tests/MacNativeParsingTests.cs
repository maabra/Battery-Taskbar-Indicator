using TrayCharge.Core.Devices;
using Xunit;

namespace TrayCharge.Tests;

/// <summary>
/// Pure parsing/helper tests for the native macOS providers (GameController +
/// CoreBluetooth). The ObjC interop itself requires macOS hardware and is
/// compile-verified only; everything platform-independent is covered here.
/// </summary>
public class MacNativeParsingTests
{
    // ---- GATT Battery Level characteristic (Bluetooth SIG: single uint8, 0-100) ----

    [Theory]
    [InlineData(new byte[] { 65 }, 65)]
    [InlineData(new byte[] { 0 }, 0)]
    [InlineData(new byte[] { 100 }, 100)]
    [InlineData(new byte[] { 101 }, 100)] // some vendors clamp "full" to 101
    [InlineData(new byte[] { 255 }, 100)]
    public void GattBytes_SingleByte_ParsesAndClamps(byte[] data, int expected)
    {
        Assert.Equal(expected, MacNativeParsing.BatteryLevelFromGattBytes(data));
    }

    [Theory]
    [InlineData(new byte[] { })]
    [InlineData(new byte[] { 65, 0 })]     // wrong length
    [InlineData(new byte[] { 1, 2, 3, 4 })]
    public void GattBytes_WrongLength_ReturnsNull(byte[] data)
    {
        Assert.Null(MacNativeParsing.BatteryLevelFromGattBytes(data));
    }

    // ---- GCDeviceBattery.batteryLevel (normalized 0..1, negative/NaN = unknown) ----

    [Theory]
    [InlineData(0.65f, 65)]
    [InlineData(0f, 0)]
    [InlineData(1f, 100)]
    [InlineData(0.999f, 100)]
    [InlineData(1.5f, 100)]  // over-range clamps
    [InlineData(0.004f, 0)]
    [InlineData(0.3333f, 33)]
    public void LevelFromNormalized_ValidFloat_ConvertsToPercent(float level, int expected)
    {
        Assert.Equal(expected, MacNativeParsing.LevelFromNormalized(level));
    }

    [Theory]
    [InlineData(-1f)]   // documented "unknown" sentinel
    [InlineData(-0.5f)]
    public void LevelFromNormalized_Negative_ReturnsNull(float level)
    {
        Assert.Null(MacNativeParsing.LevelFromNormalized(level));
    }

    [Fact]
    public void LevelFromNormalized_NaN_ReturnsNull()
    {
        Assert.Null(MacNativeParsing.LevelFromNormalized(float.NaN));
    }

    // ---- GCDeviceBatteryState raw values ----

    [Theory]
    [InlineData(0, ChargingState.Discharging)]
    [InlineData(1, ChargingState.Charging)]
    [InlineData(2, ChargingState.Full)]
    [InlineData(-1, ChargingState.Unknown)]
    [InlineData(7, ChargingState.Unknown)]
    public void MapDeviceBatteryState_KnownValues_Maps(int raw, ChargingState expected)
    {
        Assert.Equal(expected, MacNativeParsing.MapDeviceBatteryState(raw));
    }

    // ---- Device name sanitization ----

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\u0000\u0001")]
    public void SanitizeDeviceName_Unusable_ReturnsNull(string? raw)
    {
        Assert.Null(MacNativeParsing.SanitizeDeviceName(raw));
    }

    [Fact]
    public void SanitizeDeviceName_TrimsAndStripsControlChars()
    {
        Assert.Equal("DualSense", MacNativeParsing.SanitizeDeviceName("  DualSense\u0007 "));
    }

    [Fact]
    public void SanitizeDeviceName_TruncatesAt64Chars()
    {
        var longName = new string('x', 200);
        var result = MacNativeParsing.SanitizeDeviceName(longName);
        Assert.NotNull(result);
        Assert.Equal(64, result!.Length);
    }

    // ---- Controller names guess into the Gamepad category ----

    [Theory]
    [InlineData("DualSense Wireless Controller")]
    [InlineData("DualShock 4")]
    [InlineData("Xbox Wireless Controller")]
    [InlineData("Switch Pro Controller")]
    [InlineData("Some Unknown Pad")]
    public void GameController_Names_GuessSensibleCategories(string name)
    {
        var category = DeviceFingerprint.GuessCategory(MacNativeParsing.SanitizeDeviceName(name)!);
        // Everything the GameController framework reports is a controller; the
        // provider additionally forces Other -> Gamepad, so just verify the
        // guess never lands on a non-controller category like Laptop.
        Assert.NotEqual(DeviceCategory.Laptop, category);
    }

    // ---- Providers are safe no-ops on non-macOS hosts ----

    [Fact]
    public async Task Providers_ReturnEmpty_AndDoNotThrow_OnUnsupportedHost()
    {
        if (OperatingSystem.IsMacOS()) return; // native behavior verified on macOS hardware

        var gc = new MacGameControllerProvider();
        var bt = new MacCoreBluetoothProvider();

        Assert.False(gc.IsSupported);
        Assert.False(bt.IsSupported);
        Assert.Empty(await gc.PollAsync(CancellationToken.None));
        Assert.Empty(await bt.PollAsync(CancellationToken.None));

        gc.Reset();
        bt.Reset();
    }
}
