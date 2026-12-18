using SkiaSharp;
using TrayCharge.Core.Config;
using TrayCharge.Core.Devices;
using TrayCharge.Core.Tray;

namespace TrayCharge.Tests;

public sealed class TrayTests
{
    private static readonly Device[] FourDevices =
    [
        new() { Id = "d1", Name = "Mouse", Category = DeviceCategory.Mouse, BatteryPct = 90, ChargingState = ChargingState.Full },
        new() { Id = "d2", Name = "Keyboard", Category = DeviceCategory.Keyboard, BatteryPct = 60, ChargingState = ChargingState.Discharging },
        new() { Id = "d3", Name = "Gamepad", Category = DeviceCategory.Gamepad, BatteryPct = 15, ChargingState = ChargingState.Discharging },
        new() { Id = "d4", Name = "Headset", Category = DeviceCategory.Headset, BatteryPct = 5, ChargingState = ChargingState.Discharging },
    ];

    [Theory]
    [InlineData(16)]
    [InlineData(20)]
    [InlineData(24)]
    [InlineData(32)]
    public void IconRenderer_AllLayoutsAndStyles_ProduceExactSizeWithVisiblePixels(int size)
    {
        var renderer = new IconRenderer();
        var appearance = new AppearanceConfig();

        foreach (var layout in Enum.GetValues<GroupLayout>())
        foreach (var style in Enum.GetValues<IconStyle>())
        {
            var group = new TrayGroup { Name = "Test", Layout = layout, Style = style };
            using var bmp = renderer.Render(group, FourDevices, appearance, size);

            Assert.Equal(size, bmp.Width);
            Assert.Equal(size, bmp.Height);
            Assert.True(CountVisiblePixels(bmp) > 0, $"Empty render for {layout}/{style} at {size}px");
        }
    }

    [Fact]
    public void IconRenderer_Grid2x2_At16px_HasFourDistinctColoredRegions()
    {
        var renderer = new IconRenderer();
        var appearance = new AppearanceConfig { Padding = 0 };
        var group = new TrayGroup { Name = "Quad", Layout = GroupLayout.Grid2x2 };

        using var bmp = renderer.Render(group, FourDevices, appearance, 16);
        var distinct = new HashSet<uint>();
        // Sample the fill region (left edge) of each of the 4 quadrants:
        // cellW = (16 - 1) / 2 = 7.5, left cols start at 0, right cols at 8.5 -> 9
        int[] xs = [0, 9];
        int[] ys = [3, 11];
        foreach (var y in ys)
        foreach (var x in xs)
        {
            var c = bmp.GetPixel(x, y);
            if (c.Alpha > 200) distinct.Add((uint)c);
        }

        Assert.Equal(4, distinct.Count);
    }

    [Fact]
    public void IconRenderer_NullBattery_UsesUnknownColor()
    {
        var a = new AppearanceConfig();
        var dev = new Device { Id = "u1", Name = "Unknown", BatteryPct = null, IsConnected = true };
        var color = IconRenderer.ResolveStateColor(dev, a);
        var expected = IconRenderer.ParseColor(a.StateColors.Unknown, SKColors.Gray);
        Assert.Equal(expected.Red, color.Red);
        Assert.Equal(expected.Green, color.Green);
        Assert.Equal(expected.Blue, color.Blue);
    }

    [Fact]
    public void TooltipBuilder_TruncatesToWindowsLimit()
    {
        var many = Enumerable.Range(1, 20)
            .Select(i => new Device { Id = $"d{i}", Name = $"Super Long Peripheral Device Name {i}", BatteryPct = 50 })
            .ToList();
        var tip = TooltipBuilder.Build(many);
        Assert.True(tip.Length <= TooltipBuilder.WindowsMaxLength);
    }

    private static int CountVisiblePixels(SKBitmap bmp)
    {
        var count = 0;
        for (var y = 0; y < bmp.Height; y++)
        for (var x = 0; x < bmp.Width; x++)
            if (bmp.GetPixel(x, y).Alpha > 0) count++;
        return count;
    }
}
