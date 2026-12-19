using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using TrayCharge.Core.Safety;

namespace TrayCharge.App;

public sealed class AlertPresenter
{
    private Window? _osdWindow;
    private DispatcherTimer? _closeTimer;

    public void Show(string title, string message, bool playSound, string accentHex = "#3DA5FF")
    {
        if (playSound)
        {
#if WINDOWS
            TrayCharge.Devices.Windows.WindowsContextProbe.PlayAlertBeep();
#endif
        }

        Dispatcher.UIThread.Post(() =>
        {
            _closeTimer?.Stop();
            _osdWindow?.Close();

            var accent = Color.TryParse(accentHex, out var c) ? c : Color.Parse("#3DA5FF");
            var win = new Window
            {
                Width = 320,
                MaxWidth = 420,
                SizeToContent = SizeToContent.WidthAndHeight,
                SystemDecorations = SystemDecorations.None,
                Topmost = true,
                ShowInTaskbar = false,
                CanResize = false,
                Background = new SolidColorBrush(Color.Parse("#EE1A1D24")),
                Content = new Border
                {
                    BorderBrush = new SolidColorBrush(accent),
                    BorderThickness = new Thickness(2, 1, 1, 1),
                    CornerRadius = new CornerRadius(2),
                    Padding = new Thickness(12, 10),
                    Child = new StackPanel
                    {
                        Spacing = 4,
                        Children =
                        {
                            new TextBlock
                            {
                                // Uppercase + heavy weight cramps glyphs together; keep the
                                // level word in title case with breathing room so spacing reads
                                // correctly at small sizes.
                                Text = title,
                                FontSize = 11,
                                FontWeight = FontWeight.SemiBold,
                                LetterSpacing = 0.6,
                                Foreground = new SolidColorBrush(accent)
                            },
                            new TextBlock
                            {
                                Text = message,
                                FontSize = 12,
                                FontWeight = FontWeight.Normal,
                                LetterSpacing = 0.2,
                                Foreground = Brushes.White,
                                TextWrapping = TextWrapping.Wrap
                            }
                        }
                    }
                }
            };

            win.PointerPressed += (_, _) => win.Close();

            _osdWindow = win;
            win.Show();

            var screen = win.Screens.Primary;
            if (screen is not null)
            {
                var wa = screen.WorkingArea;
                var scale = screen.Scaling > 0 ? screen.Scaling : 1.0;
                var w = (int)Math.Ceiling(win.Bounds.Width * scale);
                var h = (int)Math.Ceiling(win.Bounds.Height * scale);
                win.Position = new PixelPoint(
                    wa.Right - w - (int)(16 * scale),
                    wa.Bottom - h - (int)(16 * scale));
            }

            _closeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
            _closeTimer.Tick += (_, _) =>
            {
                _closeTimer.Stop();
                win.Close();
            };
            _closeTimer.Start();
        });
    }

    public void ShowAlert(Alert alert, bool soundEnabled)
    {
        var accent = alert.Level switch
        {
            AlertLevel.Emergency => "#FF4D4F",
            AlertLevel.Critical => "#FF4D4F",
            AlertLevel.Warning => "#FFB020",
            AlertLevel.Overcharge => "#00E5FF",
            AlertLevel.AbnormalDrain => "#FF7A45",
            AlertLevel.StuckReading => "#A78BFA",
            _ => "#3DA5FF"
        };
        Show($"TrayCharge · {alert.Level}", alert.Message, soundEnabled, accent);
    }
}
