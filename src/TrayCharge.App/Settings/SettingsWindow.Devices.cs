using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using TrayCharge.Core.Config;
using TrayCharge.Core.Devices;
using TrayCharge.Core.Safety;

namespace TrayCharge.App;

public sealed partial class SettingsWindow
{
    private static readonly TimeSpan GraphWindow = TimeSpan.FromHours(24);

    /// <summary>The tiles on screen by device id, to put the keyboard focus back after a rebuild.</summary>
    private readonly Dictionary<string, Button> _deviceTiles = new(StringComparer.Ordinal);

    // ---------- tab ----------

    private Control BuildDevicesTab()
    {
        _deviceTiles.Clear();
        var devices = _controller.GetDevices();
        var refresh = Form.Button("Refresh", () => _controller.DeviceManager.ForceRefresh(), tip: "Ask all devices again (F5)");
        DockPanel.SetDock(refresh, Dock.Right);

        var panel = new StackPanel
        {
            Spacing = 12,
            Children = { new DockPanel { Children = { refresh, Form.Heading($"DEVICES ({devices.Count})") } } }
        };

        if (devices.Count == 0)
        {
            panel.Children.Add(new Border
            {
                Classes = { "card" },
                Child = new StackPanel
                {
                    Spacing = 10,
                    Children =
                    {
                        new TextBlock { Text = "No battery devices found yet", FontSize = 14, FontWeight = FontWeight.SemiBold },
                        Form.Hint("Turn on or connect a wireless device. It appears here by itself, usually within half a minute."),
                        Form.ButtonRow(Form.Button("Try it with demo devices", () =>
                        {
                            Edit("demo", () => _controller.Config.General.DemoDevices = true);
                            RefreshAll();
                        }))
                    }
                }
            });
            return panel;
        }

        var tiles = new WrapPanel();
        foreach (var device in devices.OrderByDescending(d => d.IsConnected)) tiles.Children.Add(BuildDeviceTile(device));
        panel.Children.Add(tiles);
        return panel;
    }

    private Button BuildDeviceTile(Device device)
    {
        var appearance = _controller.Config.Appearance;
        var hidden = _controller.IsHidden(device.Id);
        var glyph = Ui.DeviceGlyph(device, appearance);
        glyph.Margin = new Thickness(0, 0, 10, 0);

        var level = new TextBlock
        {
            Text = Ui.LevelText(device),
            FontSize = 15,
            FontWeight = FontWeight.Bold,
            Foreground = Ui.StateBrush(device, appearance),
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            [DockPanel.DockProperty] = Dock.Right
        };
        var tile = Form.Button("", () => Select(deviceId: device.Id), "tile");
        tile.Tag = device.Id;
        tile.Width = 262;
        tile.Margin = new Thickness(0, 0, 10, 10);
        tile.Opacity = device.IsConnected && !hidden ? 1.0 : 0.6;
        tile.Classes.Set("selected", _selectedDeviceId == device.Id);
        Avalonia.Automation.AutomationProperties.SetName(tile, $"{device.DisplayName}, {Ui.LevelText(device)}");
        tile.Content = new StackPanel
        {
            Spacing = 7,
            Children =
            {
                new DockPanel
                {
                    Children =
                    {
                        glyph,
                        level,
                        new TextBlock { Text = device.DisplayName, FontSize = 13, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center }
                    }
                },
                Ui.LevelBar(device, appearance, 6),
                new TextBlock
                {
                    Text = Ui.StatusText(device, _controller.History.Estimate(device)) + (hidden ? " · hidden" : ""),
                    FontSize = 11,
                    Foreground = Ui.Muted,
                    TextTrimming = TextTrimming.CharacterEllipsis
                }
            }
        };
        return _deviceTiles[device.Id] = tile;
    }

    // ---------- inspector ----------

    private void RefreshInspector()
    {
        _inspector.Children.Clear();
        _inspectorPanel!.IsVisible = _tab is Tab.Devices or Tab.Groups or Tab.Appearance;
        if (_tab == Tab.Groups && _controller.Config.Groups.FirstOrDefault(g => g.Id == _selectedGroupId) is { } group)
            BuildGroupInspector(group);
        else if (_tab == Tab.Devices && _controller.GetDevices().FirstOrDefault(d => d.Id == _selectedDeviceId) is { } device)
            BuildDeviceInspector(device);
        else if (_tab == Tab.Devices)
            _inspector.Children.Add(Form.Hint("Select a device to rename it, see its history or change when it warns you."));
        else if (_tab == Tab.Groups)
            _inspector.Children.Add(Form.Hint("Select a group to change its name, layout and icon style."));
        else
            BuildGeometryInspector();
    }

    /// <summary>Changes a device's settings; the entry is only stored while something is set.</summary>
    private void EditDevice(string id, string key, Action<DeviceSettings> change) => Edit($"device:{id}:{key}", () =>
    {
        var stored = _controller.Config.Devices;
        var settings = stored.GetValueOrDefault(id) ?? new DeviceSettings();
        change(settings);
        if (settings.IsDefault) stored.Remove(id);
        else stored[id] = settings;
    });

    private void BuildDeviceInspector(Device device)
    {
        var settings = _controller.Config.Devices.GetValueOrDefault(device.Id) ?? new DeviceSettings();
        var estimate = _controller.History.Estimate(device);

        _inspector.Children.Add(new TextBlock { Text = device.DisplayName, FontWeight = FontWeight.Bold, FontSize = 15, TextWrapping = TextWrapping.Wrap });
        _inspector.Children.Add(new DockPanel
        {
            Children =
            {
                new TextBlock { Text = Ui.LevelText(device), FontSize = 24, FontWeight = FontWeight.Bold, Foreground = Ui.StateBrush(device, _controller.Config.Appearance), Margin = new Thickness(0, 0, 10, 0) },
                new TextBlock { Text = Ui.StatusText(device, estimate), FontSize = 12, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center }
            }
        });

        var samples = _controller.History.GetSamples(device.Id, GraphWindow);
        _inspector.Children.Add(Form.Heading("LAST 24 HOURS"));
        _inspector.Children.Add(samples.Count > 1
            ? new HistoryGraph(samples, GraphWindow)
            : Form.Hint("The graph fills in while TrayCharge runs."));

        _inspector.Children.Add(Form.Heading("DEVICE"));
        var name = new TextBox { Text = settings.Alias ?? "", Watermark = device.Name, FontSize = 12 };
        name.TextChanged += (_, _) => EditDevice(device.Id, "alias", s => s.Alias = string.IsNullOrWhiteSpace(name.Text) ? null : name.Text);
        name.LostFocus += (_, _) => RefreshContent();
        _inspector.Children.Add(Form.Row("Name", name));

        var categories = Enum.GetValues<DeviceCategory>().Select(c => ((DeviceCategory?)c, Form.Friendly(c))).Prepend((null, "Detect automatically")).ToList();
        DeviceCategory? current = DeviceCategoryParsing.TryParse(settings.CategoryOverride, out var parsed) ? parsed : null;
        _inspector.Children.Add(Form.Row("Type", Form.Choice(categories, current, value =>
        {
            EditDevice(device.Id, "category", s => s.CategoryOverride = value?.ToString());
            RefreshContent();
        })));
        _inspector.Children.Add(Form.Toggle("Hide from the tray", settings.Hidden, value =>
        {
            EditDevice(device.Id, "hidden", s => s.Hidden = value);
            RefreshContent();
        }));
        _inspector.Children.Add(BuildCustomIconEditor(settings.CustomIconPath, path => EditDevice(device.Id, "icon", s => s.CustomIconPath = path)));

        _inspector.Children.Add(Form.Heading("ALERTS"));
        _inspector.Children.Add(Form.Toggle("No alerts for this device", settings.MuteAlerts, value =>
        {
            EditDevice(device.Id, "mute", s => s.MuteAlerts = value);
            RefreshInspector();
        }));
        if (!settings.MuteAlerts)
        {
            var warning = _controller.Config.Alerts.Warning;
            _inspector.Children.Add(Form.Toggle("Own low battery level", settings.LowThreshold.HasValue, value =>
            {
                EditDevice(device.Id, "low-own", s => s.LowThreshold = value ? warning : null);
                RefreshInspector();
            }));
            _inspector.Children.Add(settings.LowThreshold is { } low
                ? Form.Slider("Warn at", 5, 60, 1, low, Form.Percent, value => EditDevice(device.Id, "low", s => s.LowThreshold = (int)value))
                : Form.Hint($"Warns at {warning}%, like all other devices."));
        }

        _inspector.Children.Add(Form.Heading("DETAILS"));
        var details = new List<string> { $"Reported as: {device.Name}", $"Source: {device.Source}" };
        if (device.VoltageMv is { } millivolts) details.Add($"Voltage: {millivolts / 1000.0:0.00} V");
        if (device.Rssi is { } rssi) details.Add($"Signal: {rssi} dBm");
        if (device.IsCoarseLevel) details.Add("This device only reports rough steps, not an exact percentage.");
        details.Add($"ID: {device.Id}");
        _inspector.Children.Add(new SelectableTextBlock { Text = string.Join('\n', details), FontSize = 11, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap });
    }

    private Control BuildCustomIconEditor(string? path, Action<string?> setPath)
    {
        var hasIcon = !string.IsNullOrWhiteSpace(path);
        var choose = Form.Button(hasIcon ? "Change icon…" : "Choose icon…", async () =>
        {
            if (await PickFileAsync("Choose an icon", new FilePickerFileType("PNG or SVG image") { Patterns = ["*.png", "*.svg"] }) is not { } file) return;
            setPath(file);
            RefreshInspector();
            RefreshContent();
        });
        var clear = Form.Button("Use built-in", () =>
        {
            setPath(null);
            RefreshInspector();
            RefreshContent();
        });
        choose.IsEnabled = !_controller.IsSafeMode;
        clear.IsVisible = hasIcon;
        return Form.Row(hasIcon ? $"Custom icon: {Path.GetFileName(path)}" : "Custom icon (PNG or SVG)", Form.ButtonRow(choose, clear));
    }
}
