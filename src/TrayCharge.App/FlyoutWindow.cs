using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using TrayCharge.Core.Devices;
using TrayCharge.Core.Tray;

namespace TrayCharge.App;

public sealed class FlyoutWindow : Window
{
    private readonly AppController _controller;
    private readonly Action _openSettings;
    private readonly StackPanel _listPanel = new() { Spacing = 6 };
    private readonly ToggleSwitch _pinToggle;
    private readonly Button _muteBtn;

    public bool IsPinned => _pinToggle.IsChecked == true;

    public FlyoutWindow(AppController controller, Action openSettings)
    {
        _controller = controller;
        _openSettings = openSettings;

        Width = 310;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 460;
        SystemDecorations = SystemDecorations.None;
        Topmost = true;
        ShowInTaskbar = false;
        CanResize = false;

        _pinToggle = new ToggleSwitch
        {
            OnContent = "Pinned",
            OffContent = "Pin",
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center
        };

        var refreshBtn = new Button { Content = "Refresh", Classes = { "blocky" }, FontSize = 11 };
        refreshBtn.Click += (_, _) => _controller.DeviceManager.ForceRefresh();

        _muteBtn = new Button { Content = "Mute 1h", Classes = { "blocky" }, FontSize = 11 };
        _muteBtn.Click += (_, _) =>
        {
            if (_controller.MutedUntil.HasValue && DateTimeOffset.UtcNow < _controller.MutedUntil.Value)
                _controller.MutedUntil = null;
            else
                _controller.MutedUntil = DateTimeOffset.UtcNow.AddHours(1);
            UpdateMuteText();
        };

        var settingsBtn = new Button { Content = "Settings", Classes = { "accent" }, FontSize = 11 };
        settingsBtn.Click += (_, _) =>
        {
            Hide();
            _openSettings();
        };

        var header = new DockPanel
        {
            Margin = new Thickness(0, 0, 0, 8),
            Children =
            {
                new TextBlock
                {
                    Text = "TRAYCHARGE",
                    FontSize = 12,
                    FontWeight = FontWeight.Bold,
                    LetterSpacing = 1.2,
                    VerticalAlignment = VerticalAlignment.Center
                }
            }
        };
        DockPanel.SetDock(_pinToggle, Dock.Right);
        header.Children.Add(_pinToggle);

        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Margin = new Thickness(0, 10, 0, 0),
            Children = { refreshBtn, _muteBtn, settingsBtn }
        };

        Content = new Border
        {
            BorderBrush = new SolidColorBrush(Color.Parse("#2A2F3A")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(2),
            Padding = new Thickness(12),
            Child = new DockPanel
            {
                Children =
                {
                    header,
                    footer,
                    new ScrollViewer
                    {
                        MaxHeight = 320,
                        Content = _listPanel
                    }
                }
            }
        };
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);

        Deactivated += (_, _) =>
        {
            if (!IsPinned) Hide();
        };

        Opened += (_, _) =>
        {
            MaterialHelper.Apply(this, _controller.Config.Appearance);
            ApplyContextOpacity();
            Refresh();
            PositionNearTray();
        };

        _controller.ContextChanged += OnContextChanged;
        Closed += (_, _) => _controller.ContextChanged -= OnContextChanged;
    }

    private void OnContextChanged() => Dispatcher.UIThread.Post(ApplyContextOpacity);

    /// <summary>
    /// Context-aware flyout opacity rules: the flyout dims while a fullscreen app is in
    /// the foreground (when configured) and follows <c>Rules.MaximizedOpacity</c> for
    /// zoomed windows — mirroring the tray-icon dimming so flyout and icons stay in sync
    /// on Windows, Linux, and macOS.
    /// </summary>
    public void ApplyContextOpacity()
    {
        var rules = _controller.Config.Appearance.Rules;
        var opacity = 1.0;
        if (_controller.IsFullscreen && rules.DimInFullscreen)
            opacity = Math.Min(opacity, 0.8);
        if (_controller.IsForegroundMaximized)
            opacity = Math.Min(opacity, Math.Clamp(rules.MaximizedOpacity, 0.5, 1.0));
        Opacity = opacity;
    }

    public void Refresh()
    {
        UpdateMuteText();
        MaterialHelper.Apply(this, _controller.Config.Appearance);
        _listPanel.Children.Clear();

        var devices = _controller.GetVisibleDevices();
        if (devices.Count == 0)
        {
            _listPanel.Children.Add(new TextBlock
            {
                Text = "No battery devices detected yet.",
                Foreground = new SolidColorBrush(Color.Parse("#9CA3AF")),
                FontSize = 12,
                Margin = new Thickness(0, 12)
            });
            return;
        }

        foreach (var d in devices)
        {
            _listPanel.Children.Add(BuildDeviceRow(d));
        }
    }

    private Control BuildDeviceRow(Device d)
    {
        var skColor = IconRenderer.ResolveStateColor(d, _controller.Config.Appearance);
        var avColor = Color.FromArgb(skColor.Alpha, skColor.Red, skColor.Green, skColor.Blue);
        var pct = d.BatteryPct ?? 0;

        var pctText = !d.IsConnected
            ? "Offline"
            : (d.BatteryPct.HasValue ? $"{pct}%" : "?");

        var sub = !d.IsConnected
            ? $"Last seen {FormatAgo(d.LastSeen)}"
            : $"{d.Category} · {d.ConnectionLabel}" + (d.ChargingState == ChargingState.Charging ? " · Charging" : "");

        var row = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#881A1D24")),
            BorderBrush = new SolidColorBrush(Color.Parse("#2A2F3A")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(2),
            Padding = new Thickness(8, 6),
            Opacity = d.IsConnected ? 1.0 : 0.55,
            Child = new StackPanel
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
                                Text = pctText,
                                FontSize = 12,
                                FontWeight = FontWeight.Bold,
                                Foreground = new SolidColorBrush(avColor),
                                [DockPanel.DockProperty] = Dock.Right
                            },
                            new TextBlock
                            {
                                Text = d.DisplayName,
                                FontSize = 12,
                                FontWeight = FontWeight.SemiBold,
                                TextTrimming = TextTrimming.CharacterEllipsis
                            }
                        }
                    },
                    new ProgressBar
                    {
                        Minimum = 0,
                        Maximum = 100,
                        Value = d.IsConnected ? pct : 0,
                        Height = 5,
                        CornerRadius = new CornerRadius(1),
                        Foreground = new SolidColorBrush(avColor),
                        Background = new SolidColorBrush(Color.Parse("#2A2F3A"))
                    },
                    new TextBlock
                    {
                        Text = sub,
                        FontSize = 10,
                        Foreground = new SolidColorBrush(Color.Parse("#9CA3AF"))
                    }
                }
            }
        };

        return row;
    }

    private void PositionNearTray()
    {
        var screen = Screens.Primary;
        if (screen is null) return;
        var wa = screen.WorkingArea;
        var scale = screen.Scaling > 0 ? screen.Scaling : 1.0;
        var wPx = (int)(Width * scale);
        var hPx = (int)((Height > 0 && !double.IsNaN(Height) ? Height : 340) * scale);

        if (OperatingSystem.IsMacOS())
            Position = new PixelPoint(wa.Right - wPx - (int)(12 * scale), wa.Y + (int)(12 * scale));
        else
            Position = new PixelPoint(wa.Right - wPx - (int)(12 * scale), wa.Bottom - hPx - (int)(12 * scale));
    }

    private void UpdateMuteText()
    {
        var muted = _controller.MutedUntil.HasValue && DateTimeOffset.UtcNow < _controller.MutedUntil.Value;
        _muteBtn.Content = muted ? "Unmute" : "Mute 1h";
    }

    private static string FormatAgo(DateTimeOffset time)
    {
        var span = DateTimeOffset.UtcNow - time;
        if (span.TotalMinutes < 1) return "just now";
        if (span.TotalHours < 1) return $"{(int)span.TotalMinutes}m ago";
        if (span.TotalDays < 1) return $"{(int)span.TotalHours}h ago";
        return $"{(int)span.TotalDays}d ago";
    }
}
