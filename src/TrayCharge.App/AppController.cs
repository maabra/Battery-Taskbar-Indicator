using System.Text.Json;
using TrayCharge.Core.Config;
using TrayCharge.Core.Devices;
using TrayCharge.Core.Safety;

namespace TrayCharge.App;

public sealed class AppController : IDisposable
{
    public AppPaths Paths { get; }
    public ConfigStore Store { get; }
    public DiagnosticsLog Log { get; }
    public CrashGuard Guard { get; }
    public DeviceManager DeviceManager { get; }
    public AlertEngine AlertEngine { get; }
    public BatteryHealthLog HealthLog { get; }
    public SimulatedProvider SimulatedProvider { get; }

    public AppConfig Config { get; private set; }
    public bool IsSafeMode => Guard.IsSafeMode;
    public List<string> RepairMessages { get; } = new();
    public List<Alert> RecentAlerts { get; } = new();
    public DateTimeOffset? MutedUntil { get; set; }

    public bool IsFullscreen { get; private set; }
    public bool IsForegroundMaximized { get; private set; }
    public bool IsBatterySaver { get; private set; }

    private readonly Stack<string> _undoStack = new();
    private readonly string _sessionStartSnapshot;
    private readonly object _alertLock = new();
    private CancellationTokenSource? _contextCts;

#if WINDOWS
    private TrayCharge.Devices.Windows.WindowsDeviceWatcher? _watcher;
#endif

    public event Action? ConfigChanged;

    /// <summary>Raised on the polling thread whenever fullscreen/maximized context changes.</summary>
    public event Action? ContextChanged;

    public event Action<IReadOnlyList<Device>>? DevicesUpdated;
    public event Action<Alert>? AlertRaised;

    public AppController(AppPaths paths, DiagnosticsLog log, CrashGuard guard, bool forceDemo)
    {
        Paths = paths;
        Log = log;
        Guard = guard;
        Store = new ConfigStore(paths);
        AlertEngine = new AlertEngine();
        HealthLog = new BatteryHealthLog(paths.LogsDir);
        SimulatedProvider = new SimulatedProvider();

        var loadResult = Store.Load();
        RepairMessages.AddRange(loadResult.Messages);
        foreach (var msg in loadResult.Messages)
            Log.Info("Config", msg);

        Config = loadResult.Config;
        if (forceDemo)
            Config.General.DemoDevices = true;

        if (Guard.IsSafeMode)
        {
            Config = SafeModePolicy.Apply(Config);
            RepairMessages.Add("Safe Mode active: Opaque UI, custom icons disabled, slower polling.");
        }

        _sessionStartSnapshot = JsonSerializer.Serialize(Config, ConfigStore.JsonOptions);

        var providers = new List<IDeviceProvider>();
        providers.Add(new HeadsetControlProvider(log));
#if WINDOWS
        providers.Add(new TrayCharge.Devices.Windows.WindowsSystemBatteryProvider());
        providers.Add(new TrayCharge.Devices.Windows.XInputProvider());
        providers.Add(new TrayCharge.Devices.Windows.GamingInputProvider());
        providers.Add(new TrayCharge.Devices.Windows.BluetoothPnpBatteryProvider());
        providers.Add(new TrayCharge.Devices.Windows.BleGattBatteryProvider(log));
        providers.Add(new TrayCharge.Devices.Windows.VendorHidBatteryProvider(log));
#endif
        providers.Add(new LinuxSysfsProvider());
        providers.Add(new UPowerDBusProvider());
        providers.Add(new UPowerProvider());
        providers.Add(new BlueZProvider());
        providers.Add(new MacIoRegProvider());
        providers.Add(new MacGameControllerProvider(log));
        providers.Add(new MacCoreBluetoothProvider(log));

        if (Config.General.DemoDevices)
            providers.Add(SimulatedProvider);

        DeviceManager = new DeviceManager(providers, log)
        {
            BasePollMs = Config.General.BasePollMs,
            StaleGracePeriod = TimeSpan.FromMinutes(Math.Max(0, Config.General.StaleGraceMinutes)),
#if WINDOWS
            IsBatterySaverOn = () => Config.Appearance.Rules.BatterySaverMinimal &&
                                      TrayCharge.Devices.Windows.WindowsContextProbe.IsBatterySaverOn()
#endif
        };

        DeviceManager.DevicesChanged += OnDevicesChanged;

#if OSX
        TrayCharge.Core.Devices.MacContextProbe.Diagnostics = Log;
#endif
    }

    public void Start()
    {
        // Always persist a valid config early so first-run creates config.json
        if (!File.Exists(Paths.ConfigPath))
            Store.Save(Config);

        // Self-heal a stale login entry (app moved/reinstalled since it was
        // registered) so start-with-OS keeps working without user intervention.
        if (!Guard.IsSafeMode && Config.General.StartWithOS)
        {
#if WINDOWS
            TrayCharge.Devices.Windows.WindowsStartup.RepairIfStale();
#else
            if (StartupManager.IsSupported) StartupManager.RepairIfStale();
#endif
        }

        DeviceManager.Start();

#if WINDOWS
        _watcher = new TrayCharge.Devices.Windows.WindowsDeviceWatcher();
        _watcher.DeviceChanged += () => DeviceManager.ForceRefresh();
        _watcher.SystemResumed += () => DeviceManager.OnSystemWake();
        _watcher.Start();
#endif

        _contextCts = new CancellationTokenSource();
        _ = Task.Run(() => ContextPollLoopAsync(_contextCts.Token));
    }

    public void PushUndoSnapshot()
    {
        var snap = JsonSerializer.Serialize(Config, ConfigStore.JsonOptions);
        if (_undoStack.Count > 0 && _undoStack.Peek() == snap) return;
        _undoStack.Push(snap);
        if (_undoStack.Count > 50)
        {
            var items = _undoStack.Take(50).Reverse().ToList();
            _undoStack.Clear();
            foreach (var it in items) _undoStack.Push(it);
        }
    }

    public bool CanUndo => _undoStack.Count > 0;

    public void Undo()
    {
        if (_undoStack.Count == 0) return;
        var json = _undoStack.Pop();
        var restored = JsonSerializer.Deserialize<AppConfig>(json, ConfigStore.JsonOptions);
        if (restored is null) return;
        Config = restored;
        ApplyConfigLive(pushUndo: false);
    }

    public void RevertToSessionStart()
    {
        var restored = JsonSerializer.Deserialize<AppConfig>(_sessionStartSnapshot, ConfigStore.JsonOptions);
        if (restored is null) return;
        PushUndoSnapshot();
        Config = restored;
        ApplyConfigLive(pushUndo: false);
    }

    public void ApplyConfigLive(bool pushUndo = false)
    {
        if (pushUndo) PushUndoSnapshot();

        var repairs = ConfigRepairer.Repair(Config);
        foreach (var r in repairs)
        {
            RepairMessages.Add(r);
            Log.Info("Repair", r);
        }

        DeviceManager.BasePollMs = Config.General.BasePollMs;
        DeviceManager.StaleGracePeriod = TimeSpan.FromMinutes(Math.Max(0, Config.General.StaleGraceMinutes));
        DeviceManager.SetProvidersEnabled(SimulatedProvider, Config.General.DemoDevices);

        // Synced even in safe mode so users stuck in a crash loop can still
        // turn start-with-OS off (and on) from settings.
#if WINDOWS
        TrayCharge.Devices.Windows.WindowsStartup.SetEnabled(Config.General.StartWithOS);
#else
        if (StartupManager.IsSupported)
            StartupManager.SetEnabled(Config.General.StartWithOS);
#endif

        _ = Store.SaveAsync(Config);
        ConfigChanged?.Invoke();
    }

    public IReadOnlyList<Device> GetVisibleDevices()
    {
        var list = DeviceManager.GetDevices();
        return list.Select(d =>
        {
            if (!Config.Devices.TryGetValue(d.Id, out var ds)) return d;
            if (!string.IsNullOrWhiteSpace(ds.Alias))
                d = d with { CustomAlias = ds.Alias };
            if (DeviceCategoryParsing.TryParse(ds.CategoryOverride, out var cat) && cat != d.Category)
                d = d with { Category = cat };
            return d;
        }).ToList();
    }

    public IReadOnlyList<TrayGroup> GetEffectiveGroups(IReadOnlyList<Device> devices)
    {
        if (Config.Groups.Count > 0) return Config.Groups;

        // Default: one single-device tray icon per non-hidden connected device
        return devices
            .Where(d => d.IsConnected && !(Config.Devices.TryGetValue(d.Id, out var ds) && ds.Hidden))
            .Take(8)
            .Select(d => new TrayGroup
            {
                Id = $"auto-{d.Id}",
                Name = d.DisplayName,
                DeviceIds = [d.Id],
                Layout = GroupLayout.Single,
                Style = Config.Appearance.DefaultStyle
            })
            .ToList();
    }

    private void OnDevicesChanged(IReadOnlyList<Device> devices)
    {
        var ctx = new AlertContext(
            IsFullscreen,
            MutedUntil.HasValue && DateTimeOffset.UtcNow < MutedUntil.Value);

        var newlyRaised = new List<Alert>();
        lock (_alertLock)
        {
            foreach (var d in devices)
            {
                HealthLog.Record(d);
                int? customLow = Config.Devices.TryGetValue(d.Id, out var ds) ? ds.LowThreshold : null;
                var raised = AlertEngine.Evaluate(d, Config.Alerts, ctx, customLow);
                foreach (var alert in raised)
                {
                    RecentAlerts.Insert(0, alert);
                    if (RecentAlerts.Count > 50) RecentAlerts.RemoveAt(RecentAlerts.Count - 1);
                    newlyRaised.Add(alert);
                }
            }
        }

        foreach (var alert in newlyRaised)
        {
            Log.Info("Alert", $"[{alert.Level}/{alert.Delivery}] {alert.Message}");
            AlertRaised?.Invoke(alert);
        }

        DevicesUpdated?.Invoke(devices);
    }

    private async Task ContextPollLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
#if WINDOWS
            var fs = TrayCharge.Devices.Windows.WindowsContextProbe.IsFullscreenActive();
            var maximized = TrayCharge.Devices.Windows.WindowsContextProbe.IsForegroundMaximized();
            var bs = TrayCharge.Devices.Windows.WindowsContextProbe.IsBatterySaverOn();
            if (fs != IsFullscreen || maximized != IsForegroundMaximized || bs != IsBatterySaver)
            {
                IsFullscreen = fs;
                IsForegroundMaximized = maximized;
                IsBatterySaver = bs;
                ConfigChanged?.Invoke();
                ContextChanged?.Invoke();
            }
#else
            // On Linux the probe returns null when the window state is unknown (Wayland-only
            // session, missing xprop, non-EWMH window manager); keep the last known state.
            if (OperatingSystem.IsLinux())
            {
                var fs = TrayCharge.Core.Devices.LinuxContextProbe.IsFullscreenActive();
                var maximized = TrayCharge.Core.Devices.LinuxContextProbe.IsForegroundMaximized();
                if ((fs ?? IsFullscreen) != IsFullscreen || (maximized ?? IsForegroundMaximized) != IsForegroundMaximized)
                {
                    if (fs.HasValue) IsFullscreen = fs.Value;
                    if (maximized.HasValue) IsForegroundMaximized = maximized.Value;
                    ConfigChanged?.Invoke();
                    ContextChanged?.Invoke();
                }
            }
            else if (OperatingSystem.IsMacOS())
            {
                // Same unknown-state-safe contract as Linux: the probe returns null when
                // window state cannot be determined (owner info withheld, no window server).
                var fs = TrayCharge.Core.Devices.MacContextProbe.IsFullscreenActive();
                var maximized = TrayCharge.Core.Devices.MacContextProbe.IsForegroundMaximized();
                if ((fs ?? IsFullscreen) != IsFullscreen || (maximized ?? IsForegroundMaximized) != IsForegroundMaximized)
                {
                    if (fs.HasValue) IsFullscreen = fs.Value;
                    if (maximized.HasValue) IsForegroundMaximized = maximized.Value;
                    ConfigChanged?.Invoke();
                    ContextChanged?.Invoke();
                }
            }
#endif
            try { await Task.Delay(5_000, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
    }

    public void Dispose()
    {
        _contextCts?.Cancel();
        _contextCts?.Dispose();
#if WINDOWS
        _watcher?.Dispose();
#endif
        DeviceManager.DevicesChanged -= OnDevicesChanged;
        DeviceManager.Dispose();
    }
}
