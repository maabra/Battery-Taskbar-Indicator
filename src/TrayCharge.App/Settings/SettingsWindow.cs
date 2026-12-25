using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using TrayCharge.Core.Config;
using TrayCharge.Core.Devices;
using TrayCharge.Core.Tray;

namespace TrayCharge.App;

/// <summary>
/// The settings window: navigation on the left, the tab's content in the middle, details of the
/// selection on the right. Every change applies at once and can be undone.
/// </summary>
public sealed partial class SettingsWindow : Window
{
    /// <summary>Changes to the same setting within this time are one undo step (dragging a slider, typing a name).</summary>
    private const int EditGroupMs = 1_500;
    private const int MaxPreviewGroups = 8;

    private readonly AppController _controller;
    private readonly AlertPresenter _alerts;
    private readonly IconRenderer _renderer = new();
    private readonly Action _restartApp;

    private Tab _tab = Tab.Devices;
    private string? _selectedDeviceId;
    private string? _selectedGroupId;
    private ThemeManagerWindow? _themeManager;

    private readonly WrapPanel _darkPreview = new() { Orientation = Orientation.Horizontal };
    private readonly WrapPanel _lightPreview = new() { Orientation = Orientation.Horizontal };
    private readonly ContentControl _content = new();
    private readonly StackPanel _inspector = new() { Spacing = 12 };
    private readonly Dictionary<Tab, Button> _tabButtons = [];
    private readonly Button _undo;
    private readonly TextBlock _status = new() { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(12) };

    private string? _lastEdit;
    private long _lastEditAt;
    private bool _pointerDown;
    private bool _refreshWaiting;

    private enum Tab { Devices, Groups, Appearance, Alerts, General }

    public SettingsWindow(AppController controller, AlertPresenter alerts, Action restartApp)
    {
        _controller = controller;
        _alerts = alerts;
        _restartApp = restartApp;

        Title = "TrayCharge Settings";
        Width = 1120;
        Height = 740;
        MinWidth = 900;
        MinHeight = 580;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        _undo = Form.Button("Undo", Undo, tip: "Undo the last change (Ctrl+Z)");
        _statusTimer.Tick += (_, _) => ShowStatus("");

        Content = BuildShell();
        MaterialHelper.Apply(this, _controller.Config.Appearance);

        // The window is only hidden, except when the app or the desktop session ends.
        Closing += (_, e) =>
        {
            if (e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown) return;
            e.Cancel = true;
            _themeManager?.Close();
            Hide();
        };
        Opened += (_, _) => RefreshAll();
        KeyDown += OnKeyDown;

        // Rebuilding the content under a pressed pointer would swallow the click or the drag.
        AddHandler(PointerPressedEvent, (_, _) => _pointerDown = true, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, (_, _) => PointerUp(), RoutingStrategies.Tunnel, handledEventsToo: true);
        _content.PointerExited += (_, _) => RunWaitingRefresh();

        _controller.DevicesUpdated += () => Dispatcher.UIThread.Post(() =>
        {
            if (!IsVisible) return;
            RefreshPreview();
            if (_tab is not (Tab.Devices or Tab.Groups)) return;
            if (CanRebuild()) RefreshKeepingFocus();
            else _refreshWaiting = true;
        });
        _controller.ConfigChanged += () => Dispatcher.UIThread.Post(() =>
        {
            MaterialHelper.Apply(this, _controller.Config.Appearance);
            _undo.IsEnabled = _controller.CanUndo;
            if (IsVisible) RefreshPreview();
        });
    }

    // ---------- editing ----------

    /// <summary>Changes the config as one undoable step; quick repeats of the same <paramref name="key"/> join the step.</summary>
    private void Edit(string key, Action change)
    {
        var now = Environment.TickCount64;
        if (!_controller.Edit(_ => change(), newUndoStep: key != _lastEdit || now - _lastEditAt > EditGroupMs)) return;
        (_lastEdit, _lastEditAt) = (key, now);
        RefreshThemeInUse();
        ShowStatus("");
    }

    private void Undo()
    {
        if (!_controller.CanUndo) return;
        _lastEdit = null;
        _controller.Undo();
        RefreshAll();
        ShowStatus("Undone.");
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        var command = e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta;
        if (command && e.Key == Key.Z && e.Source is not TextBox)
        {
            Undo();
            e.Handled = true;
        }
        else if (command && e.Key is >= Key.D1 and <= Key.D5)
        {
            SelectTab((Tab)(e.Key - Key.D1));
            e.Handled = true;
        }
        else if (e.Key == Key.F5)
        {
            _controller.DeviceManager.ForceRefresh();
            e.Handled = true;
        }
    }

    private void ShowStatus(string text, bool isError = false)
    {
        _status.Text = text;
        _status.Foreground = isError ? Ui.Error : Ui.Success;
        ToolTip.SetTip(_status, text.Length > 0 ? text : null);
        _statusTimer.Stop();
        if (text.Length > 0) _statusTimer.Start();
    }

    // ---------- refreshing ----------

    private bool CanRebuild()
        => !_pointerDown && (_tab != Tab.Groups || !(_content.IsPointerOver || _content.IsKeyboardFocusWithin));

    private void PointerUp()
    {
        _pointerDown = false;
        if (_refreshWaiting) Dispatcher.UIThread.Post(RunWaitingRefresh, DispatcherPriority.Background);
    }

    private void RunWaitingRefresh()
    {
        if (!_refreshWaiting || !CanRebuild()) return;
        RefreshKeepingFocus();
    }

    private void RefreshKeepingFocus()
    {
        var focused = (FocusManager?.GetFocusedElement() as Control)?.Tag as string;
        RefreshContent();
        // The inspector may be in the middle of an edit; it only shows live data for a device.
        if (_selectedDeviceId is not null && !_inspector.IsKeyboardFocusWithin && !_inspector.IsPointerOver) RefreshInspector();
        if (focused is not null && _deviceTiles.TryGetValue(focused, out var tile)) tile.Focus();
    }

    private void RefreshAll()
    {
        _undo.IsEnabled = _controller.CanUndo;
        RefreshPreview();
        RefreshContent();
        RefreshInspector();
    }

    private void RefreshContent()
    {
        _refreshWaiting = false;
        _content.Content = _tab switch
        {
            Tab.Groups => BuildGroupsTab(),
            Tab.Appearance => BuildAppearanceTab(),
            Tab.Alerts => BuildAlertsTab(),
            Tab.General => BuildGeneralTab(),
            _ => BuildDevicesTab()
        };
    }

    private void SelectTab(Tab tab)
    {
        _tab = tab;
        ShowStatus("");
        foreach (var (id, button) in _tabButtons) button.Classes.Set("active", id == tab);
        RefreshContent();
        RefreshInspector();
        _contentScroll?.ScrollToHome();
    }

    private void Select(string? deviceId = null, string? groupId = null)
    {
        (_selectedDeviceId, _selectedGroupId) = (deviceId, groupId);
        RefreshContent();
        RefreshInspector();
        if (deviceId is not null && _deviceTiles.TryGetValue(deviceId, out var tile)) tile.Focus();
    }

    // ---------- shell ----------

    private ScrollViewer? _contentScroll;
    private Border? _inspectorPanel;

    private DockPanel BuildShell()
    {
        var root = new DockPanel();
        if (_controller.IsSafeMode) root.Children.Add(Docked(BuildSafeModeBanner(), Dock.Top));
        root.Children.Add(Docked(BuildPreviewBanner(), Dock.Top));

        var navigation = new StackPanel
        {
            Spacing = 4,
            Children =
            {
                new TextBlock { Text = "TRAYCHARGE", FontSize = 14, FontWeight = FontWeight.Bold, LetterSpacing = 1.5, Margin = new Thickness(12, 0, 0, 10) },
                NavigationButton(Tab.Devices, "Devices"),
                NavigationButton(Tab.Groups, "Tray icons & groups"),
                NavigationButton(Tab.Appearance, "Appearance"),
                NavigationButton(Tab.Alerts, "Alerts & history"),
                NavigationButton(Tab.General, "General & diagnostics")
            }
        };
        _tabButtons[_tab].Classes.Add("active");
        root.Children.Add(Docked(SidePanel(navigation, 200, new Thickness(0, 0, 1, 0), new Thickness(8, 14)), Dock.Left));

        _inspector.Margin = new Thickness(14);
        _inspectorPanel = SidePanel(new ScrollViewer { Content = _inspector }, 300, new Thickness(1, 0, 0, 0), default);
        root.Children.Add(Docked(_inspectorPanel, Dock.Right));

        _content.Margin = new Thickness(18, 16);
        _contentScroll = new ScrollViewer { Content = _content };
        root.Children.Add(_contentScroll);
        return root;
    }

    private static Control Docked(Control control, Dock dock)
    {
        DockPanel.SetDock(control, dock);
        return control;
    }

    private static Border SidePanel(Control child, double width, Thickness border, Thickness padding) => new()
    {
        Width = width,
        Background = Ui.Brush("#AA15181F"),
        BorderBrush = Ui.Border,
        BorderThickness = border,
        Padding = padding,
        Child = child
    };

    private Button NavigationButton(Tab tab, string label)
    {
        var button = Form.Button(label, () => SelectTab(tab), "nav-tab", $"Ctrl+{(int)tab + 1}");
        _tabButtons[tab] = button;
        return button;
    }

    private Border BuildSafeModeBanner()
    {
        var recover = Form.Button("Leave safe mode and restart", () =>
        {
            _controller.Guard.Recover();
            _restartApp();
        });
        DockPanel.SetDock(recover, Dock.Right);
        return new Border
        {
            Background = Ui.Brush("#7F1D1D"),
            Padding = new Thickness(14, 8),
            Child = new DockPanel
            {
                Children =
                {
                    recover,
                    new TextBlock
                    {
                        Text = "Safe mode: custom icons and window effects are off, because TrayCharge kept closing unexpectedly or was started that way. Your settings are kept.",
                        Foreground = Brushes.White,
                        TextWrapping = TextWrapping.Wrap,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, 0, 12, 0)
                    }
                }
            }
        };
    }

    private Border BuildPreviewBanner()
    {
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(14, 0, 0, 0),
            [DockPanel.DockProperty] = Dock.Right,
            Children =
            {
                _undo,
                Form.Button("Revert all", () =>
                {
                    _lastEdit = null;
                    _controller.RevertToSessionStart();
                    RefreshAll();
                    ShowStatus("Back to the settings from when TrayCharge started.");
                }, tip: "Go back to the settings from when TrayCharge started")
            }
        };

        static Border Taskbar(Control icons, string background) => new()
        {
            Background = Ui.Brush(background),
            Padding = new Thickness(8, 4),
            MinHeight = 44,
            Child = icons
        };
        var light = Taskbar(_lightPreview, "#F3F3F3");
        Grid.SetColumn(light, 2);

        _status.Margin = new Thickness(14, 0, 0, 0);
        return new Border
        {
            Background = Ui.Brush("#AA161920"),
            BorderBrush = Ui.Border,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(18, 10),
            Child = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    new DockPanel { Children = { Form.Heading("TRAY PREVIEW ON DARK AND LIGHT TASKBARS"), _status } },
                    new DockPanel
                    {
                        Children =
                        {
                            actions,
                            new Grid { ColumnDefinitions = new ColumnDefinitions("*,10,*"), Children = { Taskbar(_darkPreview, "#1C1C1C"), light } }
                        }
                    }
                }
            }
        };
    }

    private void RefreshPreview()
    {
        _darkPreview.Children.Clear();
        _lightPreview.Children.Clear();

        var devices = _controller.GetVisibleDevices();
        var groups = _controller.GetEffectiveGroups(devices);
        if (groups.Count == 0)
        {
            _darkPreview.Children.Add(new TextBlock { Text = "No devices yet", FontSize = 11, Foreground = Ui.Muted, Margin = new Thickness(4, 8) });
            return;
        }

        // Fewer sizes per icon once there are many icons, so that all of them fit.
        int[] sizes = groups.Count <= 2 ? [16, 24, 32] : groups.Count <= 4 ? [16, 32] : [24];
        foreach (var group in groups.Take(MaxPreviewGroups))
        {
            var members = group.DeviceIds.Select(id => devices.FirstOrDefault(d => d.Id == id)).OfType<Device>().ToList();
            _darkPreview.Children.Add(PreviewIcons(group, members, sizes, dark: true));
            _lightPreview.Children.Add(PreviewIcons(group, members, sizes, dark: false));
        }
    }

    private StackPanel PreviewIcons(TrayGroup group, List<Device> devices, int[] sizes, bool dark)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(6, 2), Height = 32, Background = Brushes.Transparent };
        foreach (var size in sizes) row.Children.Add(Ui.IconImage(RenderIcon(group, devices, size, dark), size));
        ToolTip.SetTip(row, group.Name);
        return row;
    }

    private byte[] RenderIcon(TrayGroup group, IReadOnlyList<Device> devices, int size, bool dark)
        => _renderer.RenderPng(group, devices, _controller.Config.Appearance, size, darkTaskbar: dark, showPercent: group.ShowPercent);
}
