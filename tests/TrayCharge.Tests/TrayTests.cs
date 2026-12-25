using System.Text.Json.Nodes;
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
    public void CustomIconLoader_RasterizesSelfContainedSvg()
    {
        var path = Path.Combine(Path.GetTempPath(), $"traycharge-icon-{Guid.NewGuid():N}.svg");
        File.WriteAllText(path, """
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24">
              <rect x="2" y="2" width="20" height="20" fill="#ff0000" />
            </svg>
            """);

        try
        {
            using var bitmap = CustomIconLoader.TryLoad(path, null, out var repair);
            Assert.NotNull(bitmap);
            Assert.Null(repair);
            Assert.Equal(128, bitmap.Width);
            Assert.Equal(128, bitmap.Height);
            Assert.True(CountVisiblePixels(bitmap) > 0);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("<svg xmlns='http://www.w3.org/2000/svg'><image href='https://example.invalid/icon.png'/></svg>")]
    [InlineData("<svg xmlns='http://www.w3.org/2000/svg' onload='alert(1)'><rect width='10' height='10'/></svg>")]
    [InlineData("<!DOCTYPE svg [<!ENTITY x 'boom'>]><svg xmlns='http://www.w3.org/2000/svg'><text>&x;</text></svg>")]
    public void CustomIconLoader_RejectsUnsafeSvg(string svg)
    {
        var path = Path.Combine(Path.GetTempPath(), $"traycharge-icon-{Guid.NewGuid():N}.svg");
        File.WriteAllText(path, svg);

        try
        {
            using var bitmap = CustomIconLoader.TryLoad(path, null, out var repair);
            Assert.Null(bitmap);
            Assert.Contains("failed to decode", repair, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void CustomIconLoader_MissingFileFallsBackToBuiltIn()
    {
        var path = Path.Combine(Path.GetTempPath(), $"missing-traycharge-icon-{Guid.NewGuid():N}.svg");
        using var bitmap = CustomIconLoader.TryLoad(path, null, out var repair);

        Assert.Null(bitmap);
        Assert.Contains("not found", repair, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TooltipBuilder_TruncatesToWindowsLimit()
    {
        var many = Enumerable.Range(1, 20)
            .Select(i => new Device { Id = $"d{i}", Name = $"Super Long Peripheral Device Name {i}", BatteryPct = 50 })
            .ToList();
        var tip = TooltipBuilder.Build(many);
        Assert.True(tip.Length <= TooltipBuilder.WindowsMaxLength);
        Assert.EndsWith("more", tip);

        var two = TooltipBuilder.Build(many.Take(2).ToList(), detail: _ => "about 3 h left");
        Assert.Equal("Super Long Peripheral Device Name 1 50%, about 3 h left\nSuper Long Peripheral Device Name 2 50%, about 3 h left", two);
    }

    [Fact]
    public void ResolveStateColor_LevelRamp_InterpolatesRedToGreen()
    {
        var appearance = new AppearanceConfig { StateColors = { UseLevelRamp = true } };

        var low = IconRenderer.ResolveStateColor(
            new Device { Id = "a", Name = "RampLow", BatteryPct = 0, IsConnected = true, ChargingState = ChargingState.Discharging }, appearance);
        var mid = IconRenderer.ResolveStateColor(
            new Device { Id = "b", Name = "RampMid", BatteryPct = 50, IsConnected = true, ChargingState = ChargingState.Discharging }, appearance);
        var high = IconRenderer.ResolveStateColor(
            new Device { Id = "c", Name = "RampHigh", BatteryPct = 100, IsConnected = true, ChargingState = ChargingState.Discharging }, appearance);

        // 0% is the ramp red stop, 100% the ramp green stop, 50% is yellow (red+green, little blue).
        Assert.Equal((byte)0xF0, low.Red);
        Assert.Equal((byte)0xB3, high.Green);
        Assert.True(mid.Red > mid.Green && mid.Green > mid.Blue, $"50% should be ramp yellow, got {mid}");
    }

    [Fact]
    public void ResolveStateColor_LevelRamp_DoesNotOverrideDisconnectedOrUnknown()
    {
        var appearance = new AppearanceConfig { StateColors = { UseLevelRamp = true } };

        var offline = IconRenderer.ResolveStateColor(
            new Device { Id = "a", Name = "Offline", BatteryPct = 90, IsConnected = false }, appearance);
        var unknown = IconRenderer.ResolveStateColor(
            new Device { Id = "b", Name = "Unknown", BatteryPct = null, IsConnected = true }, appearance);

        Assert.NotEqual(IconRenderer.ParseColor(appearance.StateColors.RampGreen, SKColors.Green), offline);
        Assert.NotEqual(IconRenderer.ParseColor(appearance.StateColors.RampGreen, SKColors.Green), unknown);
    }

    [Fact]
    public void IconRenderer_Badge_FlipsTextColorForContrast()
    {
        var renderer = new IconRenderer();
        var appearance = new AppearanceConfig { Padding = 0, FontWeight = 800 };

        // Full green is a light fill (black text); critical red is dark (white text).
        var lightFill = new Device { Id = "a", Name = "M", Category = DeviceCategory.Mouse, BatteryPct = 95, ChargingState = ChargingState.Full };
        var darkFill = new Device { Id = "b", Name = "M", Category = DeviceCategory.Mouse, BatteryPct = 5, ChargingState = ChargingState.Discharging };

        using var lightBmp = renderer.Render(
            new TrayGroup { Name = "L", Layout = GroupLayout.Single, Style = IconStyle.Badge }, [lightFill], appearance, 32);
        using var darkBmp = renderer.Render(
            new TrayGroup { Name = "D", Layout = GroupLayout.Single, Style = IconStyle.Badge }, [darkFill], appearance, 32);

        var lightCenter = lightBmp.GetPixel(16, 16);
        var darkCenter = darkBmp.GetPixel(16, 16);
        Assert.NotEqual((uint)lightCenter, (uint)darkCenter);
        Assert.True(CountVisiblePixels(lightBmp) > 0);
        Assert.True(CountVisiblePixels(darkBmp) > 0);
    }

    [Theory]
    [InlineData(100)]
    [InlineData(8)]
    public void IconRenderer_Badge_ThreeDigitTextStillFits(int pct)
    {
        var renderer = new IconRenderer();
        var device = new Device { Id = "a", Name = "M", Category = DeviceCategory.Mouse, BatteryPct = pct };

        foreach (var style in new[] { IconStyle.Badge, IconStyle.SilhouetteNumeric })
        {
            using var bmp = renderer.Render(
                new TrayGroup { Name = "S", Layout = GroupLayout.Single, Style = style }, [device], new AppearanceConfig(), 16);
            Assert.Equal(16, bmp.Width);
            Assert.True(CountVisiblePixels(bmp) > 0);
        }
    }

    private static int CountVisiblePixels(SKBitmap bmp)
    {
        var count = 0;
        for (var y = 0; y < bmp.Height; y++)
        for (var x = 0; x < bmp.Width; x++)
            if (bmp.GetPixel(x, y).Alpha > 0) count++;
        return count;
    }

    [Fact]
    public void RenderDeviceGlyphGallery_WritesPreviewPng()
    {
        // Contact sheet: every device category × the styles that support device shapes,
        // plus a plain-battery reference row for comparison.
        var renderer = new IconRenderer();
        var styles = new[]
        {
            IconStyle.SolidBar, IconStyle.Vertical, IconStyle.Horizontal, IconStyle.Ring,
            IconStyle.Numeric, IconStyle.SilhouetteRing, IconStyle.SilhouetteNumeric,
            IconStyle.TaskbarMinimal, IconStyle.Win11
        };
        var categories = Enum.GetValues<DeviceCategory>();

        // Rows = styles (+1 reference row of plain batteries), columns = categories.
        const int cell = 56, gap = 6;
        var width = categories.Length * (cell + gap) + gap;
        var height = (styles.Length + 1) * (cell + gap) + gap;
        using var sheet = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(sheet))
        {
            canvas.Clear(new SKColor(0x14, 0x16, 0x1C));
            var app = new AppearanceConfig { StateColors = { UseLevelRamp = true } };

            for (var c = 0; c < categories.Length; c++)
            {
                for (var s = 0; s <= styles.Length; s++)
                {
                    // Last row: plain battery (UseDeviceIcon = false) as reference.
                    var dev = new Device
                    {
                        Id = $"g{c}", Name = categories[c].ToString(),
                        Category = categories[c], BatteryPct = 65
                    };
                    var style = s < styles.Length ? styles[s] : IconStyle.SolidBar;
                    var group = new TrayGroup
                    {
                        Name = "G", Layout = GroupLayout.Single, Style = style,
                        UseDeviceIcon = s < styles.Length
                    };
                    using var bmp = renderer.Render(group, [dev], app, cell);
                    var x = gap + c * (cell + gap);
                    var y = gap + s * (cell + gap);
                    canvas.DrawBitmap(bmp, new SKRect(x, y, x + cell, y + cell));
                }
            }
        }

        var dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "src")))
            dir = Path.GetDirectoryName(dir);
        dir = Path.Combine(dir ?? AppContext.BaseDirectory, "artifacts", "preview");
        Directory.CreateDirectory(dir);
        using var img = SKImage.FromBitmap(sheet);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(Path.Combine(dir, "device-glyphs-gallery.png"), data.ToArray());
        Assert.True(File.Exists(Path.Combine(dir, "device-glyphs-gallery.png")));
    }

    [Fact]
    public void RenderStyleGallery_WritesPreviewPng()
    {
        var renderer = new IconRenderer();
        var styles = Enum.GetValues<IconStyle>();
        var levels = new (int? Pct, ChargingState Charge)[]
        {
            (82, ChargingState.Discharging),
            (35, ChargingState.Discharging),
            (8, ChargingState.Discharging),
            (70, ChargingState.Charging),
        };

        const int cell = 56, gap = 6;
        var width = styles.Length * (4 * cell + 3 * gap) + gap;
        var height = styles.Length * (cell + gap) + gap;
        using var sheet = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(sheet))
        {
            canvas.Clear(new SKColor(0x14, 0x16, 0x1C));
            for (var s = 0; s < styles.Length; s++)
            {
                for (var l = 0; l < levels.Length; l++)
                {
                    var dev = new Device
                    {
                        Id = $"g{l}", Name = "Dev",
                        BatteryPct = levels[l].Pct,
                        ChargingState = levels[l].Charge
                    };
                    var group = new TrayGroup { Name = "G", Layout = GroupLayout.Single, Style = styles[s] };
                    var app = new AppearanceConfig { StateColors = { UseLevelRamp = true } };
                    using var bmp = renderer.Render(group, [dev], app, cell);
                    canvas.DrawBitmap(bmp, new SKRect(gap + l * (cell + gap), gap + s * (cell + gap), gap + l * (cell + gap) + cell, gap + s * (cell + gap) + cell));
                }
            }
        }

        // Walk up from the test bin folder to the repo root so the gallery lands
        // somewhere easy to find: <repo>/artifacts/preview/styles-gallery.png
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "src")))
            dir = Path.GetDirectoryName(dir);
        dir = Path.Combine(dir ?? AppContext.BaseDirectory, "artifacts", "preview");
        Directory.CreateDirectory(dir);
        using var img = SKImage.FromBitmap(sheet);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(Path.Combine(dir, "styles-gallery.png"), data.ToArray());
        Assert.True(File.Exists(Path.Combine(dir, "styles-gallery.png")));
    }

    // ---------- ShowPercent wiring ----------

    [Theory]
    [InlineData(IconStyle.Numeric)]
    [InlineData(IconStyle.Badge)]
    [InlineData(IconStyle.SilhouetteNumeric)]
    [InlineData(IconStyle.TaskbarMinimal)]
    public void ShowPercentFalse_ChangesTextCentricStyles(IconStyle style)
    {
        var renderer = new IconRenderer();
        var appearance = new AppearanceConfig();
        var group = new TrayGroup { Name = "G", Layout = GroupLayout.Single, Style = style };

        using var withText = renderer.Render(group, FourDevices, appearance, 32, showPercent: true);
        using var withoutText = renderer.Render(group, FourDevices, appearance, 32, showPercent: false);

        Assert.NotEqual(Encode(withText), Encode(withoutText));
    }

    [Theory]
    [InlineData(IconStyle.SolidBar)]
    [InlineData(IconStyle.SilhouetteBar)]
    [InlineData(IconStyle.Vertical)]
    [InlineData(IconStyle.Horizontal)]
    [InlineData(IconStyle.Ring)]
    [InlineData(IconStyle.Win11)]
    public void ShowPercentFalse_LeavesNonTextStylesUnchanged(IconStyle style)
    {
        var renderer = new IconRenderer();
        var appearance = new AppearanceConfig();
        var group = new TrayGroup { Name = "G", Layout = GroupLayout.Single, Style = style };

        using var withText = renderer.Render(group, FourDevices, appearance, 32, showPercent: true);
        using var withoutText = renderer.Render(group, FourDevices, appearance, 32, showPercent: false);

        Assert.Equal(Encode(withText), Encode(withoutText));
    }

    [Fact]
    public void ShowPercentFalse_BadgeFallsBackToSilhouetteBar()
    {
        var renderer = new IconRenderer();
        var appearance = new AppearanceConfig();
        var badgeGroup = new TrayGroup { Name = "G", Layout = GroupLayout.Single, Style = IconStyle.Badge };
        var barGroup = new TrayGroup { Name = "G", Layout = GroupLayout.Single, Style = IconStyle.SilhouetteBar };

        using var badgeNoText = renderer.Render(badgeGroup, FourDevices, appearance, 32, showPercent: false);
        using var bar = renderer.Render(barGroup, FourDevices, appearance, 32);

        Assert.Equal(Encode(bar), Encode(badgeNoText));
    }

    private static byte[] Encode(SKBitmap bmp)
    {
        using var img = SKImage.FromBitmap(bmp);
        return img.Encode(SKEncodedImageFormat.Png, 100).ToArray();
    }

    // ---------- Device-shaped icons ----------

    [Theory]
    [InlineData(IconStyle.SolidBar)]
    [InlineData(IconStyle.Vertical)]
    [InlineData(IconStyle.Ring)]
    [InlineData(IconStyle.SilhouetteRing)]
    [InlineData(IconStyle.SilhouetteNumeric)]
    public void DeviceShapes_EveryCategory_RendersVisiblePixels(IconStyle style)
    {
        var renderer = new IconRenderer();
        var appearance = new AppearanceConfig();

        foreach (var category in Enum.GetValues<DeviceCategory>())
        {
            var dev = new Device { Id = "d", Name = "Dev", Category = category, BatteryPct = 55 };
            var group = new TrayGroup { Name = "G", Layout = GroupLayout.Single, Style = style, UseDeviceIcon = true };
            using var bmp = renderer.Render(group, [dev], appearance, 32);
            Assert.Equal(32, bmp.Width);
            Assert.True(CountVisiblePixels(bmp) > 0, $"Empty device-shape render for {category}/{style}");
        }
    }

    [Fact]
    public void DeviceShapes_GlyphDiffersFromBatteryFallback_ExceptOther()
    {
        // Known categories must draw a distinct glyph instead of the plain battery;
        // "Other" has no glyph and must fall back to the battery drawing.
        // (Silhouette* styles are already device-aware, so the flag changes nothing there.)
        var renderer = new IconRenderer();
        var appearance = new AppearanceConfig();

        foreach (var style in new[] { IconStyle.SolidBar, IconStyle.Vertical, IconStyle.Ring })
        foreach (var category in Enum.GetValues<DeviceCategory>())
        {
            var dev = new Device { Id = "d", Name = "Dev", Category = category, BatteryPct = 55 };
            var shaped = new TrayGroup { Name = "G", Layout = GroupLayout.Single, Style = style, UseDeviceIcon = true };
            var plain = new TrayGroup { Name = "G", Layout = GroupLayout.Single, Style = style, UseDeviceIcon = false };

            using var a = renderer.Render(shaped, [dev], appearance, 32);
            using var b = renderer.Render(plain, [dev], appearance, 32);

            if (category == DeviceCategory.Other)
                Assert.Equal(Encode(b), Encode(a));
            else
                Assert.NotEqual(Encode(b), Encode(a));
        }

        // Silhouette styles ignore the toggle — they already draw device silhouettes.
        foreach (var style in new[] { IconStyle.SilhouetteBar, IconStyle.SilhouetteRing, IconStyle.SilhouetteNumeric })
        {
            var dev = new Device { Id = "d", Name = "Dev", Category = DeviceCategory.Mouse, BatteryPct = 55 };
            var shaped = new TrayGroup { Name = "G", Layout = GroupLayout.Single, Style = style, UseDeviceIcon = true };
            var plain = new TrayGroup { Name = "G", Layout = GroupLayout.Single, Style = style, UseDeviceIcon = false };
            using var a = renderer.Render(shaped, [dev], appearance, 32);
            using var b = renderer.Render(plain, [dev], appearance, 32);
            Assert.Equal(Encode(b), Encode(a));
        }
    }

    [Fact]
    public void DeviceShapes_BothEarbuds_DifferFromEachOther()
    {
        // Left and right buds are mirrored, so their icons must not be identical.
        var renderer = new IconRenderer();
        var appearance = new AppearanceConfig();
        var group = new TrayGroup { Name = "G", Layout = GroupLayout.Single, Style = IconStyle.SolidBar, UseDeviceIcon = true };

        using var left = renderer.Render(group, [new Device { Id = "l", Name = "L", Category = DeviceCategory.EarbudLeft, BatteryPct = 50 }], appearance, 32);
        using var right = renderer.Render(group, [new Device { Id = "r", Name = "R", Category = DeviceCategory.EarbudRight, BatteryPct = 50 }], appearance, 32);

        Assert.NotEqual(Encode(left), Encode(right));
    }

    [Fact]
    public void ConfigMigrator_LegacyIconStyles_RemappedInPlace()
    {
        var root = JsonNode.Parse("""
        {
          "schemaVersion": 1,
          "groups": [
            { "Style": "Segmented" },
            { "Style": "BadgeOutline" },
            { "Style": "Win11", "Nested": { "DefaultStyle": "Segmented" } }
          ]
        }
        """)!.AsObject();

        var messages = ConfigMigrator.Migrate(root);

        Assert.Equal("SolidBar", root["groups"]![0]!["Style"]!.GetValue<string>());
        Assert.Equal("Badge", root["groups"]![1]!["Style"]!.GetValue<string>());
        Assert.Equal("Win11", root["groups"]![2]!["Style"]!.GetValue<string>());
        Assert.Equal("SolidBar", root["groups"]![2]!["Nested"]!["DefaultStyle"]!.GetValue<string>());
        Assert.Contains(messages, m => m.Contains("Segmented"));
        Assert.Contains(messages, m => m.Contains("BadgeOutline"));
    }

    [Fact]
    public void ConfigMigrator_CurrentStyles_LeftUntouched()
    {
        var root = JsonNode.Parse("""
        { "schemaVersion": 1, "groups": [ { "Style": "Win11" }, { "Style": "SilhouetteNumeric" } ] }
        """)!.AsObject();

        ConfigMigrator.Migrate(root);

        Assert.Equal("Win11", root["groups"]![0]!["Style"]!.GetValue<string>());
        Assert.Equal("SilhouetteNumeric", root["groups"]![1]!["Style"]!.GetValue<string>());
    }

    [Fact]
    public void BuiltInThemes_DeviceGlyphsThemes_EnableDeviceShapes()
    {
        var glyphThemes = ThemeLibrary.BuiltIns.Where(t => t.DeviceShapes).ToList();
        Assert.NotEmpty(glyphThemes);
        foreach (var t in glyphThemes)
            Assert.Contains("Device Glyphs", t.Name, StringComparison.Ordinal);

        // Applying a device-shape theme must turn the flag on for every group.
        var cfg = new AppConfig();
        cfg.Groups.Add(new TrayGroup { Name = "A" });
        cfg.Groups.Add(new TrayGroup { Name = "B" });
        ThemeLibrary.Apply(cfg, glyphThemes[0]);
        Assert.All(cfg.Groups, g => Assert.True(g.UseDeviceIcon));

        // Switching to a non-device theme must turn it back off.
        var plain = ThemeLibrary.BuiltIns.First(t => !t.DeviceShapes);
        ThemeLibrary.Apply(cfg, plain);
        Assert.All(cfg.Groups, g => Assert.False(g.UseDeviceIcon));
    }

    // ---------- Category override parsing ----------

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("Auto", false)]
    [InlineData(" nonsense!! ", false)]
    [InlineData("Mouse", true, DeviceCategory.Mouse)]
    [InlineData("earbud left", true, DeviceCategory.EarbudLeft)]
    [InlineData("EarbudLeft", true, DeviceCategory.EarbudLeft)]
    [InlineData("earbuds", true, DeviceCategory.EarbudLeft)]
    [InlineData("game pad", true, DeviceCategory.Gamepad)]
    [InlineData("controller", true, DeviceCategory.Gamepad)]
    [InlineData("headphones", true, DeviceCategory.Headset)]
    [InlineData("notebook", true, DeviceCategory.Laptop)]
    [InlineData("charging case", true, DeviceCategory.Case)]
    public void CategoryOverrideParsing_HandlesLenientInput(string? input, bool expected, DeviceCategory expectedCategory = DeviceCategory.Other)
    {
        Assert.Equal(expected, DeviceCategoryParsing.TryParse(input, out var cat));
        if (expected) Assert.Equal(expectedCategory, cat);
    }
}
