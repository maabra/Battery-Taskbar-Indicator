using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using TrayCharge.Core.Config;
using TrayCharge.Core.Devices;
using TrayCharge.Core.Tray;

namespace TrayCharge.App;

/// <summary>
/// Browse, apply, edit, import and export themes. Built-in themes cannot change; editing one
/// makes a copy. Custom themes are JSON files in the themes folder.
/// </summary>
public sealed class ThemeManagerWindow : Window
{
    private static readonly FilePickerFileType ThemeFiles = new("TrayCharge theme") { Patterns = ["*.json"] };

    private static readonly IReadOnlyList<Device> PreviewDevices =
    [
        new() { Id = "p1", Name = "Headset", Category = DeviceCategory.Headset, BatteryPct = 8, ChargingState = ChargingState.Discharging },
        new() { Id = "p2", Name = "Mouse", Category = DeviceCategory.Mouse, BatteryPct = 34, ChargingState = ChargingState.Discharging },
        new() { Id = "p3", Name = "Gamepad", Category = DeviceCategory.Gamepad, BatteryPct = 62, ChargingState = ChargingState.Charging },
        new() { Id = "p4", Name = "Keyboard", Category = DeviceCategory.Keyboard, BatteryPct = 100, ChargingState = ChargingState.Full },
        new() { Id = "p5", Name = "Other", Category = DeviceCategory.Other, ChargingState = ChargingState.Unknown }
    ];

    private readonly AppController _controller;
    private readonly Action _onApplied;
    private readonly IconRenderer _renderer = new();

    private readonly StackPanel _list = new() { Spacing = 4 };
    private readonly StackPanel _editor = new() { Spacing = 12, Margin = new Thickness(0, 0, 14, 0) };
    private WrapPanel _previewDark = new();
    private WrapPanel _previewLight = new();
    private readonly TextBlock _status = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Button _apply;
    private readonly Button _save;
    private readonly Button _delete;

    private UserTheme _selected;
    /// <summary>A copy of the selection that the editor changes.</summary>
    private UserTheme _draft;
    private bool _edited;
    private Button? _deleteConfirmation;

    public ThemeManagerWindow(AppController controller, Action onApplied)
    {
        _controller = controller;
        _onApplied = onApplied;
        _selected = _draft = ThemeLibrary.Find(controller.Config.Appearance.ThemeId, controller.Paths.ThemesDir) ?? ThemeLibrary.BuiltIns[0];

        Title = "TrayCharge Themes";
        Width = 960;
        Height = 700;
        MinWidth = 760;
        MinHeight = 520;
        Background = Ui.Brush("#12141A");
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && !e.Handled) Close();
        };

        _apply = Form.Button("Apply", Apply, "accent");
        _save = Form.Button("Save", Save);
        _delete = Form.Button("Delete", Delete);
        var actions = new DockPanel
        {
            Margin = new Thickness(0, 12, 0, 0),
            [DockPanel.DockProperty] = Dock.Bottom,
            Children = { Form.ButtonRow(_apply, _save, Form.Button("Duplicate", Duplicate), Form.Button("Export…", ExportAsync), _delete), _status }
        };

        var import = Form.Button("Import theme…", ImportAsync);
        import.Margin = new Thickness(0, 10, 0, 0);
        import.HorizontalAlignment = HorizontalAlignment.Stretch;
        import.HorizontalContentAlignment = HorizontalAlignment.Center;
        DockPanel.SetDock(import, Dock.Bottom);

        var left = new Border
        {
            Width = 270,
            Background = Ui.Brush("#15181F"),
            BorderBrush = Ui.Border,
            BorderThickness = new Thickness(0, 0, 1, 0),
            Padding = new Thickness(10),
            [DockPanel.DockProperty] = Dock.Left,
            Child = new DockPanel { Children = { import, new ScrollViewer { Content = _list } } }
        };
        Content = new DockPanel
        {
            Children =
            {
                left,
                new DockPanel { Margin = new Thickness(16), Children = { actions, new ScrollViewer { Content = _editor } } }
            }
        };

        ShowTheme(_selected);
    }

    // ---------- list ----------

    private void ShowTheme(UserTheme theme)
    {
        _selected = theme;
        _draft = theme.Clone(theme.Name, theme.Id);
        _edited = false;
        BuildList();
        BuildEditor();
        UpdateActions();
    }

    private void BuildList()
    {
        _list.Children.Clear();
        _list.Children.Add(Form.Heading("YOURS"));
        var customs = ThemeLibrary.LoadCustom(_controller.Paths.ThemesDir);
        foreach (var theme in customs) _list.Children.Add(ListEntry(theme));
        if (customs.Count == 0) _list.Children.Add(Form.Hint("Change any theme and save it to make your own."));

        var heading = Form.Heading("BUILT IN");
        heading.Margin = new Thickness(0, 12, 0, 0);
        _list.Children.Add(heading);
        foreach (var theme in ThemeLibrary.BuiltIns) _list.Children.Add(ListEntry(theme));
    }

    private Button ListEntry(UserTheme theme)
    {
        var inUse = _controller.Config.Appearance.ThemeId == theme.Id;
        var swatches = Form.Swatches(theme.StateColors);
        DockPanel.SetDock(swatches, Dock.Right);
        var entry = Form.Button("", () => ShowTheme(theme), "tile");
        entry.Padding = new Thickness(10, 7);
        entry.HorizontalAlignment = HorizontalAlignment.Stretch;
        entry.Classes.Set("selected", theme.Id == _selected.Id);
        entry.Content = new DockPanel
        {
            Children =
            {
                swatches,
                new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = theme.Name, FontSize = 12, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                        new TextBlock { Text = "In use", FontSize = 11, Foreground = Ui.Accent, IsVisible = inUse }
                    }
                }
            }
        };
        return entry;
    }

    // ---------- editor ----------

    private void Change(Action change)
    {
        change();
        _edited = true;
        RenderPreview();
        UpdateActions();
        ShowStatus("");
    }

    private void BuildEditor()
    {
        var t = _draft;
        _editor.Children.Clear();
        (_previewDark, _previewLight) = (new WrapPanel(), new WrapPanel()); // the old ones still belong to the old card
        _editor.Children.Add(new TextBlock { Text = _selected.Name, FontSize = 18, FontWeight = FontWeight.Bold });
        if (!string.IsNullOrWhiteSpace(_selected.Description)) _editor.Children.Add(Form.Hint(_selected.Description));

        static Border Taskbar(Control icons, string color) => new() { Background = Ui.Brush(color), Padding = new Thickness(6, 4), Child = icons };
        _editor.Children.Add(Form.Card("PREVIEW", Taskbar(_previewDark, "#1C1C1C"), Taskbar(_previewLight, "#F3F3F3")));

        var name = new TextBox { Text = t.Name, MaxLength = 48, MaxWidth = 300, HorizontalAlignment = HorizontalAlignment.Left, Width = 260, FontSize = 12 };
        name.TextChanged += (_, _) => Change(() => t.Name = name.Text?.Trim() ?? "");
        _editor.Children.Add(Form.Card("ICONS",
            Form.Row("Theme name", name),
            Form.Row("Icon style", Form.Choice(t.DefaultStyle, v =>
            {
                Change(() => t.DefaultStyle = v);
                BuildEditor();
            })),
            Form.PercentToggle(GroupLayout.Single, t.DefaultStyle, t.ShowPercent, v => Change(() => t.ShowPercent = v)),
            Form.Toggle("Draw the shape of the device", t.DeviceShapes, v => Change(() => t.DeviceShapes = v)),
            Form.Toggle("Sharpen small icons", t.PixelSnap, v => Change(() => t.PixelSnap = v)),
            Form.Slider("Corner radius", 0, ConfigRepairer.MaxCornerRadius, 1, t.CornerRadius, Form.Pixels, v => Change(() => t.CornerRadius = (int)v)),
            Form.Slider("Line width", 0, 3, 0.25, t.StrokeWidth, Form.Pixels, v => Change(() => t.StrokeWidth = v)),
            Form.Slider("Glow", 0, 1, 0.05, t.GlowStrength, Form.Fraction, v => Change(() => t.GlowStrength = v))));

        _editor.Children.Add(Form.Card("COLORS", Form.Palette(t.StateColors, (_, change) => Change(change))));

        _editor.Children.Add(Form.Card("WINDOW BACKGROUND",
            Form.Row("Material", Form.Choice(t.Material, v => Change(() => t.Material = v))),
            Form.Row("Tint", Form.Color(t.TintColor, v => Change(() => t.TintColor = v))),
            Form.Slider("Tint strength", 0, 1, 0.05, t.TintOpacity, Form.Fraction, v => Change(() => t.TintOpacity = v))));

        RenderPreview();
    }

    private void RenderPreview()
    {
        var appearance = new AppearanceConfig();
        _draft.ApplyToAppearance(appearance);
        _previewDark.Children.Clear();
        _previewLight.Children.Clear();
        foreach (var device in PreviewDevices)
        {
            var group = new TrayGroup { Name = device.Name, DeviceIds = [device.Id], Style = _draft.DefaultStyle, ShowPercent = _draft.ShowPercent, UseDeviceIcon = _draft.DeviceShapes };
            _previewDark.Children.Add(Icons(dark: true));
            _previewLight.Children.Add(Icons(dark: false));

            StackPanel Icons(bool dark)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Margin = new Thickness(6, 2, 12, 2), Height = 32 };
                foreach (var size in new[] { 16, 24, 32 })
                    row.Children.Add(Ui.IconImage(_renderer.RenderPng(group, [device], appearance, size, darkTaskbar: dark, showPercent: group.ShowPercent), size));
                return row;
            }
        }
    }

    private void UpdateActions()
    {
        _apply.Content = _edited ? "Save and apply" : "Apply";
        _save.Content = _selected.BuiltIn ? "Save as my theme" : "Save";
        _save.IsEnabled = _edited;
        _delete.IsVisible = !_selected.BuiltIn;
        _delete.Content = "Delete";
        _deleteConfirmation = null;
    }

    private void ShowStatus(string text, bool isError = false)
    {
        _status.Text = text;
        _status.Foreground = isError ? Ui.Error : Ui.Success;
    }

    // ---------- actions ----------

    /// <summary>Runs a file operation and shows why it failed; themes are never worth a crash.</summary>
    private bool TryFile(Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowStatus(ex.Message, isError: true);
            return false;
        }
    }

    /// <summary>Stores the draft; edits of a built-in theme become a new theme of the user.</summary>
    private UserTheme? SaveDraft()
    {
        var name = _draft.Name.Length > 0 ? _draft.Name : _selected.Name;
        var theme = !_selected.BuiltIn ? _draft
            : _draft.Clone(name == _selected.Name ? $"{name} (mine)" : name);
        theme.Name = !_selected.BuiltIn ? name : theme.Name;
        return TryFile(() => ThemeLibrary.SaveCustom(theme, _controller.Paths.ThemesDir)) ? theme : null;
    }

    private void Save()
    {
        if (SaveDraft() is not { } theme) return;
        var wasInUse = _controller.Config.Appearance.ThemeId == theme.Id;
        if (wasInUse) ApplyToConfig(theme);
        ShowTheme(theme);
        _onApplied();
        ShowStatus(wasInUse ? $"Saved “{theme.Name}” and updated the icons." : $"Saved “{theme.Name}”.");
    }

    private void Apply()
    {
        var theme = _edited ? SaveDraft() : _selected;
        if (theme is null) return;
        ApplyToConfig(theme);
        ShowTheme(theme);
        _onApplied();
        ShowStatus($"“{theme.Name}” is in use.");
    }

    private void ApplyToConfig(UserTheme theme) => _controller.Edit(config => ThemeLibrary.Apply(config, theme));

    private void Duplicate()
    {
        var copy = _draft.Clone($"{_draft.Name} (copy)");
        if (!TryFile(() => ThemeLibrary.SaveCustom(copy, _controller.Paths.ThemesDir))) return;
        ShowTheme(copy);
        _onApplied();
        ShowStatus($"Created “{copy.Name}”.");
    }

    private void Delete()
    {
        // The second click confirms; deleting a file cannot be undone.
        if (_deleteConfirmation is null)
        {
            _deleteConfirmation = _delete;
            _delete.Content = "Really delete?";
            return;
        }
        var name = _selected.Name;
        if (!TryFile(() => ThemeLibrary.DeleteCustom(_selected, _controller.Paths.ThemesDir))) return;
        if (_controller.Config.Appearance.ThemeId == _selected.Id) _controller.ApplyConfigLive(); // keeps the look, drops the name
        ShowTheme(ThemeLibrary.BuiltIns[0]);
        _onApplied();
        ShowStatus($"Deleted “{name}”.");
    }

    private async Task ExportAsync()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export theme",
            SuggestedFileName = string.Concat(_draft.Name.Split(Path.GetInvalidFileNameChars())) + ".traytheme.json",
            DefaultExtension = "json",
            FileTypeChoices = [ThemeFiles]
        });
        if (file?.TryGetLocalPath() is not { } path) return;
        if (TryFile(() => ThemeLibrary.Export(_draft, path))) ShowStatus($"Exported to {Path.GetFileName(path)}.");
    }

    private async Task ImportAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Import theme", AllowMultiple = false, FileTypeFilter = [ThemeFiles] });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
        if (ThemeLibrary.Import(path, _controller.Paths.ThemesDir) is not { } theme)
        {
            ShowStatus($"{Path.GetFileName(path)} is not a TrayCharge theme.", isError: true);
            return;
        }
        ShowTheme(theme);
        _onApplied();
        ShowStatus($"Imported “{theme.Name}”.");
    }
}
