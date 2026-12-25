using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using TrayCharge.Core.Devices;

namespace TrayCharge.App;

/// <summary>The panel that opens from the tray icon: every device with its level and time left.</summary>
public sealed class FlyoutWindow : Window
{
    private const double PanelWidth = 320;

    private readonly AppController _controller;
    private readonly StackPanel _list = new() { Spacing = 6 };
    private readonly PinButton _pin;
    private readonly Button _mute;
    private long _autoHiddenAt = long.MinValue / 2;

    public FlyoutWindow(AppController controller, Action openSettings)
    {
        _controller = controller;

        Title = "TrayCharge";
        Width = PanelWidth;
        SizeToContent = SizeToContent.Height;
        SystemDecorations = SystemDecorations.None;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Topmost = true;
        ShowInTaskbar = false;
        CanResize = false;

        _pin = new PinButton("Pin", "Pinned", "Keep this panel open when you click elsewhere");

        var refresh = MakeButton("Refresh", "blocky", () => _controller.DeviceManager.ForceRefresh());
        _mute = MakeButton("", "blocky", () => _controller.Mute(_controller.IsMuted ? null : TimeSpan.FromHours(1)));
        var settings = MakeButton("Settings", "accent", () =>
        {
            Hide();
            openSettings();
        });
        settings.HorizontalAlignment = HorizontalAlignment.Right;

        var header = new DockPanel
        {
            Margin = new Thickness(2, 0, 0, 10),
            [DockPanel.DockProperty] = Dock.Top,
            Children =
            {
                _pin.Button,
                new TextBlock { Text = "TRAYCHARGE", FontSize = 12, FontWeight = FontWeight.Bold, LetterSpacing = 1.2, VerticalAlignment = VerticalAlignment.Center }
            }
        };
        DockPanel.SetDock(_pin.Button, Dock.Right);

        var footer = new DockPanel
        {
            Margin = new Thickness(0, 10, 0, 0),
            [DockPanel.DockProperty] = Dock.Bottom,
            Children =
            {
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { refresh, _mute }, [DockPanel.DockProperty] = Dock.Left },
                settings
            }
        };

        Content = new Border
        {
            BorderBrush = Ui.Border,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12),
            Child = new DockPanel
            {
                Children = { header, footer, new ScrollViewer { MaxHeight = 480, Content = _list } }
            }
        };

        Deactivated += (_, _) =>
        {
            if (_pin.IsOn || !IsVisible) return;
            _autoHiddenAt = Environment.TickCount64;
            Hide();
        };
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Hide();
        };
        Opened += (_, _) =>
        {
            Refresh();
            MoveToTray();
            Activate();
        };
        SizeChanged += (_, _) => MoveToTray();

        // Kept up to date while it is open; opening it refreshes it anyway.
        void Update() => Dispatcher.UIThread.Post(() => { if (IsVisible) Refresh(); });
        _controller.DevicesUpdated += Update;
        _controller.ConfigChanged += Update;
        _controller.MuteChanged += Update;
        _controller.ContextChanged += Update;
        Closed += (_, _) =>
        {
            _controller.DevicesUpdated -= Update;
            _controller.ConfigChanged -= Update;
            _controller.MuteChanged -= Update;
            _controller.ContextChanged -= Update;
        };
    }

    public long MillisecondsSinceAutoHide => Environment.TickCount64 - _autoHiddenAt;

    private static Button MakeButton(string text, string style, Action onClick)
    {
        var button = new Button { Content = text, Classes = { style }, FontSize = 11 };
        button.Click += (_, _) => onClick();
        return button;
    }

    private void MoveToTray()
    {
        if (IsVisible && Bounds.Height > 0 && TrayCorner.Place(this, PanelWidth, Bounds.Height) is { } position)
            Position = position;
    }

    private void Refresh()
    {
        var appearance = _controller.Config.Appearance;
        MaterialHelper.Apply(this, appearance);
        Opacity = ContextOpacity();
        _mute.Content = _controller.IsMuted ? "Unmute alerts" : "Mute for 1 h";

        _list.Children.Clear();
        foreach (var device in _controller.GetVisibleDevices().OrderByDescending(d => d.IsConnected))
            _list.Children.Add(BuildRow(device));

        if (_list.Children.Count == 0)
        {
            _list.Children.Add(new TextBlock
            {
                Text = "No battery devices found yet. Turn on or connect a wireless device; it appears here by itself.",
                Foreground = Ui.Muted,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(2, 6)
            });
        }
    }

    /// <summary>The panel dims together with the tray icons in fullscreen and maximized contexts.</summary>
    private double ContextOpacity()
    {
        var rules = _controller.Config.Appearance.Rules;
        var opacity = 1.0;
        if (_controller.IsFullscreen && rules.DimInFullscreen) opacity = 0.8;
        if (_controller.IsForegroundMaximized) opacity = Math.Min(opacity, Math.Clamp(rules.MaximizedOpacity, 0.5, 1.0));
        return opacity;
    }

    private Border BuildRow(Device device)
    {
        var appearance = _controller.Config.Appearance;
        var glyph = Ui.DeviceGlyph(device, appearance);
        glyph.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(glyph, Dock.Left);

        return new Border
        {
            Classes = { "card" },
            Padding = new Thickness(10, 8),
            Opacity = device.IsConnected ? 1.0 : 0.6,
            Child = new DockPanel
            {
                Children =
                {
                    glyph,
                    new StackPanel
                    {
                        Spacing = 4,
                        Children =
                        {
                            new DockPanel
                            {
                                Children =
                                {
                                    new TextBlock
                                    {
                                        Text = Ui.LevelText(device),
                                        FontSize = 13,
                                        FontWeight = FontWeight.Bold,
                                        Foreground = Ui.StateBrush(device, appearance),
                                        Margin = new Thickness(8, 0, 0, 0),
                                        [DockPanel.DockProperty] = Dock.Right
                                    },
                                    new TextBlock { Text = device.DisplayName, FontSize = 12, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis }
                                }
                            },
                            Ui.LevelBar(device, appearance, 5),
                            new TextBlock { Text = Ui.StatusText(device, _controller.History.Estimate(device)), FontSize = 11, Foreground = Ui.Muted, TextTrimming = TextTrimming.CharacterEllipsis }
                        }
                    }
                }
            }
        };
    }

    /// <summary>A small two-state button whose label tells its state.</summary>
    private sealed class PinButton
    {
        public Button Button { get; }
        public bool IsOn { get; private set; }

        public PinButton(string off, string on, string tip)
        {
            Button = MakeButton(off, "ghost", () =>
            {
                IsOn = !IsOn;
                Button!.Content = IsOn ? on : off;
                Button.Classes.Set("on", IsOn);
            });
            ToolTip.SetTip(Button, tip);
        }
    }
}
