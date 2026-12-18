using System.Diagnostics;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using TrayCharge.Core.Safety;

namespace TrayCharge.App;

public partial class App : Application
{
    private AppController? _controller;
    private TrayController? _tray;
    private AlertPresenter? _alerts;
    private FlyoutWindow? _flyout;
    private SettingsWindow? _settings;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _controller = new AppController(Program.Paths, Program.Log, Program.Guard, Program.ForceDemo);
            _alerts = new AlertPresenter();

            _controller.AlertRaised += alert =>
            {
                if (alert.Delivery == AlertDelivery.Subtle)
                    _tray?.ShowSubtleAlertPrefix($"[{alert.Level}] {alert.DeviceName}");
                else
                    _alerts.ShowAlert(alert, _controller.Config.Alerts.Sound);
            };

            _tray = new TrayController(
                _controller,
                openSettings: ShowSettings,
                toggleFlyout: ToggleFlyout,
                quit: () =>
                {
                    _settings?.ForceClose();
                    _flyout?.Close();
                    _tray?.Dispose();
                    _controller?.Dispose();
                    desktop.Shutdown();
                });

            _settings = new SettingsWindow(_controller, restartApp: () =>
            {
                try
                {
                    var exe = Environment.ProcessPath;
                    if (!string.IsNullOrEmpty(exe))
                        Process.Start(new ProcessStartInfo { FileName = exe, UseShellExecute = true });
                }
                catch { }
                _settings?.ForceClose();
                desktop.Shutdown();
            });
            desktop.MainWindow = _settings;

            _flyout = new FlyoutWindow(_controller, ShowSettings);

            _controller.Start();
            _tray.Refresh();

            // Show repair / rollback summary once after load
            var repairs = _controller.RepairMessages
                .Where(m => m.Contains("Auto-repaired", StringComparison.OrdinalIgnoreCase) ||
                            m.Contains("Rolled back", StringComparison.OrdinalIgnoreCase) ||
                            m.Contains("Safe Mode", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (repairs.Count > 0)
            {
                _alerts.Show("TrayCharge · Recovery Notice", string.Join("\n", repairs.Take(3)), playSound: false, accentHex: "#FFB020");
            }

            if (!Program.StartMinimized && !_controller.Config.General.StartMinimized)
            {
                _settings.Show();
            }

            desktop.Exit += (_, _) =>
            {
                _tray?.Dispose();
                _controller?.Dispose();
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void ShowSettings()
    {
        if (_settings is null) return;
        _settings.Show();
        _settings.Activate();
    }

    private void ToggleFlyout()
    {
        if (_flyout is null) return;
        if (_flyout.IsVisible)
            _flyout.Hide();
        else
            _flyout.Show();
    }
}
