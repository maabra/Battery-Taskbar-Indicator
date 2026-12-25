using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using TrayCharge.Core.Config;

namespace TrayCharge.App;

public sealed partial class SettingsWindow
{
    private readonly TextBlock _themeInUse = Form.Hint("");
    private readonly List<(string Id, Button Chip)> _themeChips = [];

    /// <summary>Marks the chip of the theme in use. Does not rebuild the tab, so it is safe during a slider drag.</summary>
    private void RefreshThemeInUse()
    {
        var a = _controller.Config.Appearance;
        _themeInUse.Text = a.ThemeId is null
            ? "You changed the look yourself. Pick a theme to start over, or save yours under Manage themes."
            : $"In use: {a.PresetName}";
        foreach (var (id, chip) in _themeChips) chip.Classes.Set("chosen", id == a.ThemeId);
    }

    private Control BuildAppearanceTab()
    {
        var a = _controller.Config.Appearance;
        var panel = new StackPanel { Spacing = 14 };

        var themes = new WrapPanel();
        _themeChips.Clear();
        (_themeInUse.Parent as Panel)?.Children.Remove(_themeInUse);
        foreach (var theme in ThemeLibrary.BuiltIns.Concat(ThemeLibrary.LoadCustom(_controller.Paths.ThemesDir)))
            themes.Children.Add(ThemeChip(theme));
        panel.Children.Add(Form.Card("THEMES",
            themes,
            _themeInUse,
            Form.ButtonRow(Form.Button("Manage themes…", OpenThemeManager))));

        RefreshThemeInUse();

        panel.Children.Add(Form.Card("COLORS",
            Form.Palette(a.StateColors, (key, change) => Edit(key, change)),
            Form.Slider("Icon opacity", 0.1, 1, 0.05, a.StateOpacity, Form.Fraction, v => Edit("state-opacity", () => a.StateOpacity = v)),
            Form.Toggle("Pulse while charging", a.AnimateCharging, v => Edit("animate", () => a.AnimateCharging = v))));

        var installed = FontManager.Current.SystemFonts.Select(f => f.Name).Append("Inter").Append(a.FontFamily)
            .Where(f => !string.IsNullOrWhiteSpace(f))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.CurrentCultureIgnoreCase)
            .Select(f => (f, f)).ToList();
        panel.Children.Add(Form.Card("TEXT IN ICONS",
            Form.Row("Font", Form.Choice(installed, a.FontFamily, v => Edit("font", () => a.FontFamily = v))),
            Form.Slider("Weight", 100, 900, 100, a.FontWeight, v => $"{v:0}", v => Edit("font-weight", () => a.FontWeight = (int)v)),
            Form.Slider("Size", 5, 24, 1, a.FontSize, Form.Pixels, v => Edit("font-size", () => a.FontSize = v)),
            Form.Slider("Outline", 0, 3, 0.25, a.FontOutlineWidth, Form.Pixels, v => Edit("font-outline", () => a.FontOutlineWidth = v)),
            Form.Toggle("Sharpen small icons", a.PixelSnap, v => Edit("pixel-snap", () => a.PixelSnap = v))));

        panel.Children.Add(Form.Card("WINDOW BACKGROUND",
            Form.Row("Material", Form.Choice(a.Material, v => Edit("material", () => a.Material = v))),
            Form.Row("Tint", Form.Color(a.TintColor, v => Edit("tint", () => a.TintColor = v))),
            Form.Slider("Tint strength", 0, 1, 0.05, a.TintOpacity, Form.Fraction, v => Edit("tint-opacity", () => a.TintOpacity = v))));

        var rules = a.Rules;
        panel.Children.Add(Form.Card("ADAPT TO THE DESKTOP",
            Form.Toggle("Match the light or dark mode of the system", rules.FollowOsTheme, v => Edit("follow-os", () => rules.FollowOsTheme = v)),
            Form.Toggle("Hide the tray icons in fullscreen apps and games", rules.HideIconsInFullscreen, v => Edit("hide-fullscreen", () => rules.HideIconsInFullscreen = v)),
            Form.Toggle("Dim the tray icons in fullscreen apps and games", rules.DimInFullscreen, v => Edit("dim-fullscreen", () => rules.DimInFullscreen = v)),
            Form.Slider("Icon opacity next to a maximized window", 0.1, 1, 0.05, rules.MaximizedOpacity, Form.Fraction, v => Edit("maximized-opacity", () => rules.MaximizedOpacity = v)),
            Form.Toggle("Check less often while the computer saves battery", rules.BatterySaverMinimal, v => Edit("battery-saver", () => rules.BatterySaverMinimal = v))));

        panel.Children.Add(Form.Card("PROFILE",
            Form.Hint("A profile holds the appearance and the groups, but not your alerts and device names."),
            Form.ButtonRow(
                Form.Button("Export profile…", () => ExportAsync("Export profile", "traycharge-profile.json", file => ProfileIO.Export(file, _controller.Config))),
                Form.Button("Import profile…", () => ImportAsync("Import profile", (file, config) => ProfileIO.Import(file, config))))));
        return panel;
    }

    private Button ThemeChip(UserTheme theme)
    {
        var chip = Form.Button("", () =>
        {
            Edit($"theme:{theme.Id}", () => ThemeLibrary.Apply(_controller.Config, theme));
            RefreshAll();
        }, "blocky", string.IsNullOrWhiteSpace(theme.Description) ? null : theme.Description);
        chip.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { Form.Swatches(theme.StateColors), new TextBlock { Text = theme.Name, FontSize = 12, VerticalAlignment = VerticalAlignment.Center } }
        };
        chip.Margin = new Thickness(0, 0, 8, 8);
        _themeChips.Add((theme.Id, chip));
        return chip;
    }

    private void OpenThemeManager()
    {
        if (_themeManager is null)
        {
            _themeManager = new ThemeManagerWindow(_controller, RefreshAll);
            _themeManager.Closed += (_, _) => _themeManager = null;
            _themeManager.Show(this);
        }
        _themeManager.Activate();
    }

    private void BuildGeometryInspector()
    {
        var a = _controller.Config.Appearance;
        _inspector.Children.Add(Form.Heading("ICON SHAPE"));
        _inspector.Children.Add(Form.Slider("Padding", 0, 6, 1, a.Padding, Form.Pixels, v => Edit("padding", () => a.Padding = (int)v)));
        _inspector.Children.Add(Form.Slider("Move sideways", -4, 4, 1, a.OffsetX, Form.Pixels, v => Edit("offset", () => a.OffsetX = (int)v)));
        _inspector.Children.Add(Form.Slider("Corner radius", 0, ConfigRepairer.MaxCornerRadius, 1, a.CornerRadius, Form.Pixels, v => Edit("radius", () => a.CornerRadius = (int)v)));
        _inspector.Children.Add(Form.Slider("Line width", 0, 3, 0.25, a.StrokeWidth, Form.Pixels, v => Edit("stroke", () => a.StrokeWidth = v)));
        _inspector.Children.Add(Form.Slider("Glow", 0, 1, 0.05, a.GlowStrength, Form.Fraction, v => Edit("glow", () => a.GlowStrength = v)));
    }
}
