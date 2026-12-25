using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using TrayCharge.Core.Safety;

namespace TrayCharge.App;

public partial class App : Application
{
    /// <summary>
    /// The click that opens the tray menu or flyout also deactivates an open flyout. Within this
    /// time a click on the icon means "close it", not "open it again".
    /// </summary>
    private const int ReopenGuardMs = 300;

    private static readonly TimeSpan TrayTeardownTime = TimeSpan.FromMilliseconds(200);

    private readonly List<PosixSignalRegistration> _signals = [];
    private TrayController? _tray;
    private bool _leaving;
    private FlyoutWindow? _flyout;
    private SettingsWindow? _settings;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) Start(desktop);
        base.OnFrameworkInitializationCompleted();
    }

    private void Start(IClassicDesktopStyleApplicationLifetime desktop)
    {
        var controller = new AppController(Program.Paths, Program.Log, Program.Guard, Program.ForceDemo);
        var alerts = new AlertPresenter(ShowSettings);

        _settings = new SettingsWindow(controller, alerts, restartApp: () =>
        {
            Program.RestartRequested = true;
            Leave(desktop);
        });
        desktop.MainWindow = _settings;
        _flyout = new FlyoutWindow(controller, ShowSettings);

        var tray = _tray = new TrayController(controller, ShowSettings, ToggleFlyout, quit: () => Leave(desktop));
        controller.AlertRaised += alert =>
        {
            if (alert.Delivery == AlertDelivery.Subtle)
                tray.ShowSubtleAlertPrefix($"{AlertPresenter.TitleFor(alert.Level)}: {alert.DeviceName}");
            else
                alerts.ShowAlert(alert, controller.Config.Alerts.Sound);
        };

        desktop.Exit += (_, _) =>
        {
            tray.Dispose();
            controller.Dispose();
            foreach (var signal in _signals) signal.Dispose();
        };
        // Logging out or `kill` must save pending settings and count as a clean exit.
        foreach (var signal in new[] { PosixSignal.SIGTERM, PosixSignal.SIGINT, PosixSignal.SIGHUP })
        {
            _signals.Add(PosixSignalRegistration.Create(signal, context =>
            {
                context.Cancel = true;
                Dispatcher.UIThread.Post(() => Leave(desktop));
            }));
        }

        controller.Start();
        tray.Refresh();
        Program.Instance.ShowSettingsRequested += () => Dispatcher.UIThread.Post(ShowSettings);
        Program.Instance.StartListening();

        ShowRecoveryNotice(controller, alerts);
        if (Program.StartMinimized || controller.Config.General.StartMinimized)
        {
            // The classic lifetime shows MainWindow right after this method returns, so a start
            // in the tray has to take it away until then.
            desktop.MainWindow = null;
            Dispatcher.UIThread.Post(() => desktop.MainWindow = _settings);
        }
    }

    /// <summary>
    /// Ends the app. On Linux every tray icon has its own D-Bus connection that reports its end
    /// to the UI thread, and fails loudly when that thread is gone already. So the icons go
    /// first, and the UI thread gets a moment to hear about it.
    /// </summary>
    private void Leave(IClassicDesktopStyleApplicationLifetime desktop)
    {
        if (_leaving) return;
        _leaving = true;
        _settings?.Hide();
        _flyout?.Hide();
        _tray?.Dispose();
        DispatcherTimer.RunOnce(() => desktop.Shutdown(), TrayTeardownTime);
    }

    private static void ShowRecoveryNotice(AppController controller, AlertPresenter alerts)
    {
        var notices = controller.GetRepairMessages()
            .Where(m => m.Contains("Auto-repaired", StringComparison.OrdinalIgnoreCase) ||
                        m.Contains("Rolled back", StringComparison.OrdinalIgnoreCase) ||
                        m.Contains("Safe Mode", StringComparison.OrdinalIgnoreCase))
            .Take(3)
            .ToList();
        if (notices.Count > 0)
            alerts.Show("Recovery notice", string.Join("\n", notices), "#FFB020", playSound: false, persistent: true);
    }

    private void ShowSettings()
    {
        if (_settings is null) return;
        _settings.Show();
        if (_settings.WindowState == Avalonia.Controls.WindowState.Minimized)
            _settings.WindowState = Avalonia.Controls.WindowState.Normal;
        _settings.Activate();
    }

    private void ToggleFlyout()
    {
        if (_flyout is null) return;
        if (_flyout.IsVisible) _flyout.Hide();
        else if (_flyout.MillisecondsSinceAutoHide > ReopenGuardMs) _flyout.Show();
    }
}
