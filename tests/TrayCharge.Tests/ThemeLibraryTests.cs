using TrayCharge.Core.Config;
using TrayCharge.Core.Tray;
using Xunit;

namespace TrayCharge.Tests;

public sealed class ThemeLibraryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "traycharge-themes-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void DefaultConfig_LooksLikeTheThemeItNames()
    {
        var config = new AppConfig();
        var theme = ThemeLibrary.Find(config.Appearance.ThemeId);
        Assert.NotNull(theme);
        Assert.Equal(theme.Name, config.Appearance.PresetName);
        Assert.True(ThemeLibrary.Matches(config, theme));
    }

    public static TheoryData<string> BuiltInIds => new(ThemeLibrary.BuiltIns.Select(t => t.Id));

    [Theory]
    [MemberData(nameof(BuiltInIds))]
    public void AppliedTheme_StillMatchesAfterRepair(string id)
    {
        var theme = ThemeLibrary.Find(id)!;
        var config = new AppConfig();
        ThemeLibrary.Apply(config, theme);
        ConfigRepairer.Repair(config);
        Assert.Equal(id, config.Appearance.ThemeId);
        Assert.True(ThemeLibrary.Matches(config, theme));
    }

    [Fact]
    public void EditedColor_NoLongerMatches_ButFontDoesNotCount()
    {
        var config = new AppConfig();
        var theme = ThemeLibrary.Find(config.Appearance.ThemeId)!;
        config.Appearance.FontSize += 1;
        Assert.True(ThemeLibrary.Matches(config, theme));
        config.Appearance.StateColors.Full = "#010203";
        Assert.False(ThemeLibrary.Matches(config, theme));
    }

    [Fact]
    public void RenamedTheme_ReplacesItsOldFile()
    {
        var theme = ThemeLibrary.BuiltIns[0].Clone("First", "");
        ThemeLibrary.SaveCustom(theme, _dir);
        theme.Name = "Second";
        ThemeLibrary.SaveCustom(theme, _dir);
        Assert.Equal("Second.json", Path.GetFileName(Assert.Single(Directory.GetFiles(_dir))));
    }

    [Fact]
    public void ThemesWithTheSameName_KeepTheirOwnFiles()
    {
        ThemeLibrary.SaveCustom(ThemeLibrary.BuiltIns[0].Clone("Same", ""), _dir);
        ThemeLibrary.SaveCustom(ThemeLibrary.BuiltIns[1].Clone("Same", ""), _dir);
        Assert.Equal(2, ThemeLibrary.LoadCustom(_dir).Count);
    }

    [Fact]
    public void UnreadableFile_IsNotOverwritten()
    {
        Directory.CreateDirectory(_dir);
        var broken = Path.Combine(_dir, "Mine.json");
        File.WriteAllText(broken, "{ hand edited, not valid");
        ThemeLibrary.SaveCustom(ThemeLibrary.BuiltIns[0].Clone("Mine", ""), _dir);
        Assert.Equal("{ hand edited, not valid", File.ReadAllText(broken));
        Assert.Single(ThemeLibrary.LoadCustom(_dir));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("not json")]
    [InlineData("""{"name":"package","version":"1.0.0"}""")]
    public void Import_RejectsFilesThatAreNoTheme(string content)
    {
        Directory.CreateDirectory(_dir);
        var source = Path.Combine(_dir, "source.txt");
        File.WriteAllText(source, content);
        Assert.Null(ThemeLibrary.Import(source, Path.Combine(_dir, "themes")));
    }

    [Fact]
    public void ExportedTheme_ImportsWithANewIdentity()
    {
        var file = Path.Combine(Directory.CreateDirectory(_dir).FullName, "export.txt");
        var original = ThemeLibrary.BuiltIns[2];
        ThemeLibrary.Export(original, file);
        var imported = ThemeLibrary.Import(file, Path.Combine(_dir, "themes"));
        Assert.NotNull(imported);
        Assert.NotEqual(original.Id, imported.Id);
        Assert.Equal(original.StateColors.Full, imported.StateColors.Full);
    }

    [Theory]
    [InlineData(GroupLayout.Single, IconStyle.Badge, true)]
    [InlineData(GroupLayout.Carousel, IconStyle.Numeric, true)]
    [InlineData(GroupLayout.Stacked, IconStyle.Badge, false)]
    [InlineData(GroupLayout.Single, IconStyle.SolidBar, false)]
    public void HidingTheNumber_ChangesOnlyIconsThatHaveOne(GroupLayout layout, IconStyle style, bool showsNumber)
    {
        Assert.Equal(showsNumber, IconRenderer.ShowsNumber(layout, style));
        var device = new TrayCharge.Core.Devices.Device { Id = "a", Name = "Mouse", BatteryPct = 47, Category = TrayCharge.Core.Devices.DeviceCategory.Mouse };
        var group = new TrayGroup { Layout = layout, Style = style, DeviceIds = ["a"] };
        var renderer = new IconRenderer();
        var with = renderer.RenderPng(group, [device], new AppearanceConfig(), 32, showPercent: true);
        var without = renderer.RenderPng(group, [device], new AppearanceConfig(), 32, showPercent: false);
        Assert.Equal(showsNumber, !with.SequenceEqual(without));
    }
}
