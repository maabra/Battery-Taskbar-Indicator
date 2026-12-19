using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using TrayCharge.Core.Config;
using TrayCharge.Core.Devices;
using TrayCharge.Core.Tray;

namespace TrayCharge.App;

/// <summary>
/// Theme manager: browse built-in themes (one per reference example) and custom themes,
/// apply them, and create/edit custom themes with fully editable color palettes plus a
/// live-rendered preview. Custom themes persist as JSON in the app's themes folder and
/// can be exported/imported.
/// </summary>
public sealed class ThemeManagerWindow : Window
{
    private readonly AppController _controller;
    private readonly Action _refreshSettings;
    private readonly IconRenderer _renderer = new();

    private readonly StackPanel _themeListPanel = new() { Spacing = 6 };
    private readonly StackPanel _editorPanel = new() { Spacing = 10 };
    private readonly StackPanel _previewDark = new() { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _previewLight = new() { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _status = new() { FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#9CA3AF")) };

    private List<UserTheme> _customs = new();
    private UserTheme? _selected;
    private UserTheme _draft = new();
    private bool _allowClose;

    public ThemeManagerWindow(AppController controller, Action refreshSettings)
    {
        _controller = controller;
        _refreshSettings = refreshSettings;

        Title = "TrayCharge — Themes";
        Width = 1020;
        Height = 680;
        MinWidth = 860;
        MinHeight = 560;
        Background = new SolidColorBrush(Color.Parse("#12141A"));
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        Closing += (_, e) =>
        {
            if (!_allowClose) { e.Cancel = true; }
        };

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Margin = new Thickness(16) };

        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 0, 0, 12) };
        var importBtn = MakeButton("Import Theme…");
        importBtn.Click += async (_, _) => await ImportThemeAsync();
        var closeBtn = MakeButton("Close", "accent");
        closeBtn.Click += (_, _) => CloseWindow();
        header.Children.Add(new TextBlock { Text = "THEMES", Classes = { "section-header" }, VerticalAlignment = VerticalAlignment.Center });
        // (import/close buttons are appended after the description text below)
        header.Children.Add(new TextBlock { Text = "Built-in themes are modeled on the reference examples. Clone any theme to customize its colors.", FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#9CA3AF")), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) });
        header.Children.Add(importBtn);
        header.Children.Add(closeBtn);
        root.Children.Add(header);

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("280,*"), Margin = new Thickness(0, 8, 0, 0) };

        // Left: theme list
        var listBorder = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#161922")),
            BorderBrush = new SolidColorBrush(Color.Parse("#2A2F3A")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8),
            Margin = new Thickness(0, 0, 12, 0)
        };
        var listScroll = new ScrollViewer { Content = _themeListPanel, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        listBorder.Child = listScroll;
        Grid.SetColumn(listBorder, 0);
        body.Children.Add(listBorder);

        // Right: editor
        var editorScroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        editorScroll.Content = _editorPanel;
        Grid.SetColumn(editorScroll, 1);
        body.Children.Add(editorScroll);

        Grid.SetRow(body, 1);
        root.Children.Add(body);

        var statusBar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(0, 10, 0, 0) };
        statusBar.Children.Add(_status);
        root.Children.Add(statusBar);

        Content = root;

        ReloadThemes(selectId: _controller.Config.Appearance.ThemeId);
        SelectTheme(ThemeLibrary.Find(_controller.Config.Appearance.ThemeId) ?? ThemeLibrary.BuiltIns.FirstOrDefault());
    }

    private void CloseWindow()
    {
        _allowClose = true;
        Close();
    }

    private static Button MakeButton(string text, string cls = "blocky")
        => new() { Content = text, Classes = { cls } };

    // ---------- Theme list ----------

    private void ReloadThemes(string? selectId)
    {
        _customs = ThemeLibrary.LoadCustom(_controller.Paths.ThemesDir);
        _themeListPanel.Children.Clear();

        _themeListPanel.Children.Add(new TextBlock { Text = "BUILT-IN", FontSize = 10, Foreground = new SolidColorBrush(Color.Parse("#6B7280")), Margin = new Thickness(2, 4, 0, 2) });
        foreach (var t in ThemeLibrary.BuiltIns) _themeListPanel.Children.Add(MakeThemeRow(t));
        _themeListPanel.Children.Add(new TextBlock { Text = "CUSTOM", FontSize = 10, Foreground = new SolidColorBrush(Color.Parse("#6B7280")), Margin = new Thickness(2, 8, 0, 2) });
        if (_customs.Count == 0)
            _themeListPanel.Children.Add(new TextBlock { Text = "None yet — select a theme and press \"New from Selected\".", FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#6B7280")), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 2, 0, 4) });
        foreach (var t in _customs) _themeListPanel.Children.Add(MakeThemeRow(t));

        if (selectId is not null)
        {
            var found = ThemeLibrary.BuiltIns.FirstOrDefault(t => t.Id == selectId) ?? _customs.FirstOrDefault(t => t.Id == selectId);
            if (found is not null) SelectTheme(found);
        }
    }

    private Control MakeThemeRow(UserTheme t)
    {
        var isActive = string.Equals(_controller.Config.Appearance.ThemeId, t.Id, StringComparison.Ordinal);
        var row = new Border
        {
            Background = new SolidColorBrush(isActive ? Color.Parse("#222734") : Color.Parse("#1B1F29")),
            BorderBrush = new SolidColorBrush(isActive ? Color.Parse("#3DA5FF") : Color.Parse("#262B36")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8, 6, 8, 6),
            Margin = new Thickness(0, 0, 0, 0)
        };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };

        var sw = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        foreach (var hex in SwatchColors(t))
        {
            sw.Children.Add(new Border
            {
                Width = 10,
                Height = 10,
                CornerRadius = new CornerRadius(2),
                Background = SafeColor(hex),
                BorderBrush = new SolidColorBrush(Color.Parse("#00000066")),
                BorderThickness = new Thickness(1)
            });
        }
        Grid.SetColumn(sw, 0);

        var nameStack = new StackPanel { Spacing = 1 };
        nameStack.Children.Add(new TextBlock { Text = t.Name, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = new SolidColorBrush(Color.Parse("#E5E7EB")) });
        nameStack.Children.Add(new TextBlock { Text = t.Description, FontSize = 10, Foreground = new SolidColorBrush(Color.Parse("#8A919E")), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 170 });
        Grid.SetColumn(nameStack, 1);

        var tag = new Border
        {
            Background = new SolidColorBrush(t.BuiltIn ? Color.Parse("#232838") : Color.Parse("#1E3328")),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(5, 1, 5, 1),
            VerticalAlignment = VerticalAlignment.Center
        };
        tag.Child = new TextBlock { Text = t.BuiltIn ? "Built-in" : "Custom", FontSize = 9, Foreground = new SolidColorBrush(t.BuiltIn ? Color.Parse("#9CA3AF") : Color.Parse("#4ADE80")) };
        Grid.SetColumn(tag, 2);

        grid.Children.Add(sw);
        grid.Children.Add(nameStack);
        grid.Children.Add(tag);
        row.Child = grid;

        row.PointerPressed += (_, _) => SelectTheme(t);
        return row;
    }

    private static IEnumerable<string> SwatchColors(UserTheme t)
    {
        if (t.StateColors.UseLevelRamp)
            yield return t.StateColors.RampRed;
        yield return t.StateColors.Critical;
        yield return t.StateColors.Low;
        yield return t.StateColors.Full;
        yield return t.StateColors.Charging;
    }

    private static IBrush SafeColor(string hex)
    {
        try { return new SolidColorBrush(Color.Parse(hex)); }
        catch { return new SolidColorBrush(Color.Parse("#808080")); }
    }

    // ---------- Editor ----------

    private void SelectTheme(UserTheme? theme)
    {
        if (theme is null) return;
        _selected = theme;
        _draft = theme.Clone(theme.Name, theme.Id);
        _draft.BuiltIn = theme.BuiltIn;
        BuildEditor();
        ReloadThemes(_selected.Id); // re-render list with active highlight
    }

    private void BuildEditor()
    {
        _editorPanel.Children.Clear();
        var t = _draft;
        var isBuiltin = _selected?.BuiltIn == true;

        _editorPanel.Children.Add(new TextBlock { Text = isBuiltin ? $"{t.Name}  (built-in — edits are saved as a new custom theme)" : $"Editing custom theme: {t.Name}", Classes = { "section-header" } });

        // Live preview first so users see changes immediately.
        var previewCard = MakeCard("LIVE PREVIEW (16 / 24 / 32 px)",
            new Border { Background = new SolidColorBrush(Color.Parse("#0B0D12")), CornerRadius = new CornerRadius(4), Padding = new Thickness(10), Child = _previewDark },
            new Border { Background = new SolidColorBrush(Color.Parse("#E8EAF0")), CornerRadius = new CornerRadius(4), Padding = new Thickness(10), Child = _previewLight });
        _editorPanel.Children.Add(previewCard);

        // Name + style
        var nameBox = new TextBox { Text = t.Name, Width = 260 };
        nameBox.TextChanged += (_, _) => t.Name = nameBox.Text.Trim();
        _editorPanel.Children.Add(MakeCard("THEME",
            MakeRow("Name", nameBox),
            MakeRow("Icon Style", MakeStyleCombo()),
            MakeToggle("Show percentage text", t.ShowPercent, v => { t.ShowPercent = v; RenderPreview(); }),
            MakeToggle("Device-shaped icons (glyph + fill per device type)", t.DeviceShapes, v => { t.DeviceShapes = v; RenderPreview(); }),
            MakeRow("Pixel-snap small numeric icons", MakeToggleOnly(v => t.PixelSnap = v))));

        // Colors
        var c = t.StateColors;
        var rampToggle = MakeToggle("Continuous level ramp (red→orange→yellow→lime→green)", c.UseLevelRamp, v => { c.UseLevelRamp = v; RenderPreview(); });
        _editorPanel.Children.Add(MakeCard("THEME COLORS",
            MakeColorRow("Full", c.Full, v => { c.Full = v; RenderPreview(); }),
            MakeColorRow("Normal", c.Normal, v => { c.Normal = v; RenderPreview(); }),
            MakeColorRow("Low", c.Low, v => { c.Low = v; RenderPreview(); }),
            MakeColorRow("Critical", c.Critical, v => { c.Critical = v; RenderPreview(); }),
            MakeColorRow("Charging", c.Charging, v => { c.Charging = v; RenderPreview(); }),
            MakeColorRow("Disconnected", c.Disconnected, v => { c.Disconnected = v; RenderPreview(); }),
            MakeColorRow("Unknown", c.Unknown, v => { c.Unknown = v; RenderPreview(); }),
            rampToggle,
            MakeColorRow("Ramp 0%", c.RampRed, v => { c.RampRed = v; RenderPreview(); }),
            MakeColorRow("Ramp 25%", c.RampOrange, v => { c.RampOrange = v; RenderPreview(); }),
            MakeColorRow("Ramp 50%", c.RampYellow, v => { c.RampYellow = v; RenderPreview(); }),
            MakeColorRow("Ramp 75%", c.RampLime, v => { c.RampLime = v; RenderPreview(); }),
            MakeColorRow("Ramp 100%", c.RampGreen, v => { c.RampGreen = v; RenderPreview(); })));

        // Window appearance
        var matCombo = new ComboBox { ItemsSource = Enum.GetValues<WindowMaterial>(), SelectedItem = t.Material, Width = 180 };
        matCombo.SelectionChanged += (_, _) => { if (matCombo.SelectedItem is WindowMaterial m) { t.Material = m; RenderPreview(); } };
        var tintPicker = new ColorPicker { Color = SafeAvaloniaColor(t.TintColor), Width = 180 };
        tintPicker.ColorChanged += (_, e) => { t.TintColor = ToHex(e.NewColor); RenderPreview(); };
        _editorPanel.Children.Add(MakeCard("WINDOW APPEARANCE",
            MakeRow("Material", matCombo),
            MakeRow("Tint Color", tintPicker),
            MakeRow($"Tint Opacity ({t.TintOpacity:0.00})", MakeSlider(0, 1, t.TintOpacity, 0.05, v => { t.TintOpacity = v; })),
            MakeRow($"Corner Radius ({t.CornerRadius}px)", MakeSlider(0, 16, t.CornerRadius, 1, v => { t.CornerRadius = (int)v; })),
            MakeRow($"Stroke Width ({t.StrokeWidth:0.00})", MakeSlider(0, 3, t.StrokeWidth, 0.25, v => { t.StrokeWidth = v; })),
            MakeRow($"Glow ({t.GlowStrength:0.00})", MakeSlider(0, 1, t.GlowStrength, 0.05, v => { t.GlowStrength = v; }))));

        // Action buttons
        var applyBtn = MakeButton("Apply Theme", "accent");
        applyBtn.Click += (_, _) => ApplyDraft();
        var saveBtn = MakeButton(isBuiltin ? "Save as Custom Copy" : "Save Changes");
        saveBtn.Click += (_, _) => SaveDraft();
        var cloneBtn = MakeButton("New from Selected");
        cloneBtn.Click += (_, _) => { CloneSelected(); };
        var deleteBtn = MakeButton("Delete Theme");
        deleteBtn.IsEnabled = !isBuiltin;
        deleteBtn.Click += async (_, _) => await DeleteSelectedAsync();
        var exportBtn = MakeButton("Export…");
        exportBtn.Click += async (_, _) => await ExportThemeAsync();

        var actions = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var b in new[] { applyBtn, saveBtn, cloneBtn, deleteBtn, exportBtn })
        {
            ((Control)b).Margin = new Thickness(0, 0, 8, 0);
            actions.Children.Add(b);
        }
        _editorPanel.Children.Add(new TextBlock { Text = "ACTIONS", Classes = { "section-header" }, Margin = new Thickness(0, 6, 0, 0) });
        _editorPanel.Children.Add(actions);

        RenderPreview();
    }

    private ComboBox MakeStyleCombo()
    {
        var combo = new ComboBox { ItemsSource = Enum.GetValues<IconStyle>(), SelectedItem = _draft.DefaultStyle, Width = 200 };
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is IconStyle s) { _draft.DefaultStyle = s; RenderPreview(); }
        };
        return combo;
    }

    private Control MakeToggleOnly(Action<bool> onChange)
    {
        var toggle = new CheckBox { IsChecked = _draft.PixelSnap };
        toggle.IsCheckedChanged += (_, _) => { if (toggle.IsChecked is bool v) { onChange(v); RenderPreview(); } };
        return toggle;
    }

    // ---------- Preview ----------

    private static List<Device> PreviewDevices() =>
    [
        new() { Id = "pv1", Name = "Headset", Category = DeviceCategory.Headset, BatteryPct = 30, ChargingState = ChargingState.Discharging, Source = "preview" },
        new() { Id = "pv2", Name = "Mouse", Category = DeviceCategory.Mouse, BatteryPct = 58, ChargingState = ChargingState.Discharging, Source = "preview" },
        new() { Id = "pv3", Name = "Gamepad", Category = DeviceCategory.Gamepad, BatteryPct = 82, ChargingState = ChargingState.Charging, Source = "preview" },
        new() { Id = "pv4", Name = "Keyboard", Category = DeviceCategory.Keyboard, BatteryPct = 100, ChargingState = ChargingState.Full, Source = "preview" },
        new() { Id = "pv5", Name = "Unknown", Category = DeviceCategory.Other, BatteryPct = null, ChargingState = ChargingState.Unknown, Source = "preview" }
    ];

    private void RenderPreview()
    {
        _previewDark.Children.Clear();
        _previewLight.Children.Clear();

        var cfg = _controller.Config;
        var snapshot = cfg.Appearance;
        try
        {
            // Render against a temporary appearance so preview reflects unsaved edits.
            var previewAppearance = new AppearanceConfig();
            _draft.ApplyToAppearance(previewAppearance);

            var group = new TrayGroup { Name = "Preview", Style = _draft.DefaultStyle, ShowPercent = _draft.ShowPercent, UseDeviceIcon = _draft.DeviceShapes };
            var devices = PreviewDevices();
            foreach (var size in new[] { 16, 24, 32 })
            {
                _previewDark.Children.Add(MakePreviewImage(group, devices, previewAppearance, size, dark: true));
                _previewLight.Children.Add(MakePreviewImage(group, devices, previewAppearance, size, dark: false));
            }
        }
        catch
        {
            var msg = new TextBlock { Text = "Preview unavailable", FontSize = 11, Foreground = Brushes.Gray };
            _previewDark.Children.Add(msg);
        }
        finally
        {
            _ = snapshot;
        }
    }

    private Control MakePreviewImage(TrayGroup group, List<Device> devices, AppearanceConfig appearance, int size, bool dark)
    {
        var png = _renderer.RenderPng(group, devices, appearance, size, darkTaskbar: dark, showPercent: group.ShowPercent);
        using var ms = new MemoryStream(png);
        return new Image { Source = new Bitmap(ms), Width = size, Height = size };
    }

    // ---------- Actions ----------

    private void ApplyDraft()
    {
        if (_selected is null) return;
        _controller.PushUndoSnapshot();
        var target = _draft;
        if (_selected.BuiltIn)
        {
            // Built-ins stay pristine; apply the draft as an ad-hoc custom theme.
            target = _draft.Clone(_draft.Name);
            ThemeLibrary.SaveCustom(target, _controller.Paths.ThemesDir);
        }
        ThemeLibrary.Apply(_controller.Config, target);
        _controller.ApplyConfigLive();
        _status.Text = $"Applied “{target.Name}”.";
        _refreshSettings();
        ReloadThemes(target.Id);
    }

    private void SaveDraft()
    {
        if (_draft is null) return;
        if (_selected?.BuiltIn == true)
        {
            var copy = _draft.Clone($"{_draft.Name} (Custom)");
            ThemeLibrary.SaveCustom(copy, _controller.Paths.ThemesDir);
            _status.Text = $"Saved custom copy “{copy.Name}”.";
            _selected = copy;
        }
        else
        {
            ThemeLibrary.SaveCustom(_draft, _controller.Paths.ThemesDir);
            _status.Text = $"Saved “{_draft.Name}”.";
        }
        ReloadThemes(_selected?.Id);
        BuildEditor();
    }

    private void CloneSelected()
    {
        var copy = (_selected ?? _draft).Clone($"{(_selected ?? _draft).Name} (Copy)");
        ThemeLibrary.SaveCustom(copy, _controller.Paths.ThemesDir);
        _status.Text = $"Created custom theme “{copy.Name}”.";
        SelectTheme(copy);
    }

    private async Task DeleteSelectedAsync()
    {
        if (_selected is null || _selected.BuiltIn) return;
        var ok = await ConfirmAsync($"Delete custom theme “{_selected.Name}”? This cannot be undone.");
        if (!ok) return;
        ThemeLibrary.DeleteCustom(_selected, _controller.Paths.ThemesDir);
        _status.Text = $"Deleted “{_selected.Name}”.";
        SelectTheme(ThemeLibrary.BuiltIns.FirstOrDefault());
        ReloadThemes(null);
    }

    private async Task ExportThemeAsync()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export Theme",
            SuggestedFileName = SafeFileName((_selected ?? _draft).Name) + ".traytheme.json",
            DefaultExtension = "json"
        });
        if (file is not null)
        {
            ThemeLibrary.Export(_selected ?? _draft, file.Path.LocalPath);
            _status.Text = "Theme exported.";
        }
    }

    private async Task ImportThemeAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Import Theme", AllowMultiple = false });
        if (files.Count == 0) return;
        var theme = ThemeLibrary.Import(files[0].Path.LocalPath, _controller.Paths.ThemesDir);
        if (theme is null)
        {
            _status.Text = "Import failed: the file is not a valid TrayCharge theme.";
            return;
        }
        _status.Text = $"Imported “{theme.Name}”.";
        SelectTheme(theme);
    }

    private async Task<bool> ConfirmAsync(string message)
    {
        var tcs = new TaskCompletionSource<bool>();
        var dialog = new Window
        {
            Title = "Confirm",
            Width = 420,
            Height = 180,
            Background = new SolidColorBrush(Color.Parse("#161922")),
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var panel = new StackPanel { Spacing = 14, Margin = new Thickness(18), VerticalAlignment = VerticalAlignment.Center };
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        var yes = MakeButton("Delete", "accent");
        yes.Click += (_, _) => { tcs.TrySetResult(true); dialog.Close(); };
        var no = MakeButton("Cancel");
        no.Click += (_, _) => { tcs.TrySetResult(false); dialog.Close(); };
        buttons.Children.Add(no);
        buttons.Children.Add(yes);
        panel.Children.Add(buttons);
        dialog.Content = panel;
        dialog.Closed += (_, _) => tcs.TrySetResult(false);
        dialog.Show();
        return await tcs.Task;
    }

    private static string SafeFileName(string name)
    {
        foreach (var ch in Path.GetInvalidFileNameChars()) name = name.Replace(ch, '-');
        return string.IsNullOrWhiteSpace(name) ? "theme" : name.Trim();
    }

    private static Color SafeAvaloniaColor(string hex)
    {
        try { return Color.Parse(hex); }
        catch { return Color.Parse("#12141A"); }
    }

    private static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    // ---------- Small layout helpers (mirrors SettingsWindow) ----------

    private static StackPanel MakeCard(string header, params Control[] rows)
    {
        var card = new StackPanel { Spacing = 8 };
        card.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.Parse("#161922")),
            BorderBrush = new SolidColorBrush(Color.Parse("#2A2F3A")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(12),
            Child = BuildCardInner(header, rows)
        });
        return card;
    }

    private static StackPanel BuildCardInner(string header, Control[] rows)
    {
        var inner = new StackPanel { Spacing = 8 };
        inner.Children.Add(new TextBlock { Text = header, FontSize = 10, Foreground = new SolidColorBrush(Color.Parse("#8A919E")), FontWeight = FontWeight.SemiBold });
        foreach (var r in rows) inner.Children.Add(r);
        return inner;
    }

    private static Control MakeRow(string label, Control control)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("180,*"), Margin = new Thickness(0, 2, 0, 2) };
        grid.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = new SolidColorBrush(Color.Parse("#C6CBD4")), VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(control, 1);
        control.HorizontalAlignment = HorizontalAlignment.Left;
        grid.Children.Add(control);
        return grid;
    }

    private static Control MakeColorRow(string label, string current, Action<string> onChanged)
    {
        var picker = new ColorPicker { Color = SafeAvaloniaColor(current), Width = 180 };
        picker.ColorChanged += (_, e) => onChanged(ToHex(e.NewColor));
        return MakeRow(label, picker);
    }

    private static Control MakeToggle(string label, bool initial, Action<bool> onChanged)
    {
        var toggle = new CheckBox { IsChecked = initial, Content = label };
        toggle.IsCheckedChanged += (_, _) => { if (toggle.IsChecked is bool v) onChanged(v); };
        return toggle;
    }

    private static Slider MakeSlider(double min, double max, double value, double step, Action<double> onChanged)
    {
        var slider = new Slider { Minimum = min, Maximum = max, Value = value, Width = 220 };
        slider.ValueChanged += (_, e) => onChanged(e.NewValue);
        return slider;
    }
}
