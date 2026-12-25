using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using TrayCharge.Core.Safety;

namespace TrayCharge.App;

/// <summary>
/// Shows alerts as small popups in the corner next to the tray. Several alerts stack up, they
/// never take the keyboard focus, and they stay while the pointer rests on them.
/// </summary>
public sealed class AlertPresenter(Action openSettings)
{
    private const int MaxPopups = 4;
    private const int PopupWidth = 340;
    private const int Gap = 10;
    private static readonly TimeSpan ShortStay = TimeSpan.FromSeconds(7);
    private static readonly TimeSpan LongStay = TimeSpan.FromSeconds(20);

    private readonly List<Window> _popups = [];

    public static string TitleFor(AlertLevel level) => level switch
    {
        AlertLevel.Warning => "Low battery",
        AlertLevel.Critical => "Very low battery",
        AlertLevel.Emergency => "Battery almost empty",
        AlertLevel.Overcharge => "Still plugged in",
        AlertLevel.AbnormalDrain => "Unusually fast drain",
        AlertLevel.StuckReading => "Battery level not changing",
        AlertLevel.Charged => "Charged",
        _ => "Battery"
    };

    public void ShowAlert(Alert alert, bool soundEnabled)
    {
        var accent = alert.Level switch
        {
            AlertLevel.Emergency or AlertLevel.Critical => "#FF4D4F",
            AlertLevel.Warning => "#FFB020",
            AlertLevel.Overcharge => "#00E5FF",
            AlertLevel.AbnormalDrain => "#FF7A45",
            AlertLevel.StuckReading => "#A78BFA",
            AlertLevel.Charged => "#3DDC84",
            _ => "#3DA5FF"
        };
        Show(TitleFor(alert.Level), alert.Message, accent, soundEnabled,
            persistent: alert.Level is AlertLevel.Critical or AlertLevel.Emergency);
    }

    public void Show(string title, string message, string accentHex, bool playSound, bool persistent = false)
    {
        if (playSound) _ = Task.Run(AlertSound.Play);
        Dispatcher.UIThread.Post(() => Open(title, message, Ui.Brush(accentHex), persistent ? LongStay : ShortStay));
    }

    private void Open(string title, string message, IBrush accent, TimeSpan stay)
    {
        while (_popups.Count >= MaxPopups) _popups[0].Close();

        var close = new Button
        {
            Content = "✕",
            Classes = { "ghost" },
            FontSize = 11,
            Padding = new Thickness(6, 2),
            Focusable = false,
            VerticalAlignment = VerticalAlignment.Top,
            [DockPanel.DockProperty] = Dock.Right
        };
        ToolTip.SetTip(close, "Dismiss");

        var popup = new Window
        {
            Title = $"TrayCharge: {title}",
            Width = PopupWidth,
            SizeToContent = SizeToContent.Height,
            SystemDecorations = SystemDecorations.None,
            WindowStartupLocation = WindowStartupLocation.Manual,
            ShowActivated = false,
            ShowInTaskbar = false,
            Topmost = true,
            CanResize = false,
            Cursor = new Cursor(StandardCursorType.Hand),
            Background = Ui.Brush("#1A1D24"),
            Content = new Border
            {
                BorderBrush = Ui.Border,
                BorderThickness = new Thickness(1),
                Child = new Border
                {
                    BorderBrush = accent,
                    BorderThickness = new Thickness(3, 0, 0, 0),
                    Padding = new Thickness(12, 10, 8, 12),
                    Child = new DockPanel
                    {
                        Children =
                        {
                            close,
                            new StackPanel
                            {
                                Spacing = 3,
                                Children =
                                {
                                    new TextBlock { Text = title, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = accent },
                                    new TextBlock { Text = message, FontSize = 13, Foreground = Ui.Text, TextWrapping = TextWrapping.Wrap }
                                }
                            }
                        }
                    }
                }
            }
        };

        var timer = new DispatcherTimer { Interval = stay };
        timer.Tick += (_, _) => popup.Close();
        popup.PointerEntered += (_, _) => timer.Stop();
        popup.PointerExited += (_, _) => timer.Start();
        close.Click += (_, _) => popup.Close();
        popup.PointerPressed += (_, _) =>
        {
            popup.Close();
            openSettings();
        };
        popup.Opened += (_, _) => Arrange();
        popup.SizeChanged += (_, _) => Arrange();
        popup.Closed += (_, _) =>
        {
            timer.Stop();
            _popups.Remove(popup);
            Arrange();
        };

        _popups.Add(popup);
        // Best guess before the real height is known, so the popup does not jump across the screen.
        Place(popup, 80, 0);
        popup.Show();
        timer.Start();
    }

    private void Arrange()
    {
        var offset = 0;
        for (var i = _popups.Count - 1; i >= 0; i--) // the newest sits next to the tray
        {
            if (!_popups[i].IsVisible) continue;
            var height = (int)Math.Ceiling(_popups[i].Bounds.Height);
            Place(_popups[i], height, offset);
            offset += height + Gap;
        }
    }

    private static void Place(Window popup, int height, int offset)
    {
        if (TrayCorner.Place(popup, PopupWidth, height, offset) is { } position) popup.Position = position;
    }
}

/// <summary>Finds the screen corner next to the system tray.</summary>
internal static class TrayCorner
{
    private const int Margin = 12;

    public static PixelPoint? Place(Window window, double width, double height, double offset = 0)
    {
        if ((window.Screens.Primary ?? window.Screens.All.FirstOrDefault()) is not { } screen) return null;
        var area = screen.WorkingArea;
        var scale = screen.Scaling > 0 ? screen.Scaling : 1.0;
        int Px(double value) => (int)Math.Round(value * scale);

        // The menu bar is at the top on macOS, and so are the panels of GNOME and friends.
        // A panel at the top moves the working area down without shortening it at the bottom.
        var top = OperatingSystem.IsMacOS() ||
                  (area.Y > screen.Bounds.Y && area.Bottom >= screen.Bounds.Bottom);
        var y = top ? area.Y + Px(Margin + offset) : area.Bottom - Px(height + Margin + offset);
        return new PixelPoint(area.Right - Px(width + Margin), Math.Max(area.Y, y));
    }
}

/// <summary>Plays the desktop's own notification sound, where there is a way to do that.</summary>
internal static class AlertSound
{
    private const string FreedesktopSound = "/usr/share/sounds/freedesktop/stereo/dialog-warning.oga";

    public static void Play()
    {
#if WINDOWS
        TrayCharge.Devices.Windows.WindowsContextProbe.PlayAlertBeep();
#else
        if (OperatingSystem.IsMacOS())
            TryRun("/usr/bin/afplay", "/System/Library/Sounds/Ping.aiff");
        else if (OperatingSystem.IsLinux())
            _ = TryRun("canberra-gtk-play", "-i", "battery-low") ||
                (File.Exists(FreedesktopSound) && (TryRun("pw-play", FreedesktopSound) || TryRun("paplay", FreedesktopSound)));
#endif
    }

    private static bool TryRun(string command, params string[] arguments)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(command, arguments)
            {
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true
            });
            return process is not null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false; // player not installed
        }
    }
}
