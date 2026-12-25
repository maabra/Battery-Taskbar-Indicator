using System.Text.Json;
using TrayCharge.Core.Config;
using TrayCharge.Core.Devices;
using TrayCharge.Core.Safety;

namespace TrayCharge.App;

/// <summary>
/// Owns the configuration, the device manager and the alert engine, and tells the windows and
/// tray icons what changed. The config is only read and edited on the UI thread; the polling
/// threads work on <see cref="_live"/>, a copy that is replaced as a whole.
/// </summary>
public sealed class AppController : IDisposable
{
    private const int MaxAutomaticIcons = 8;
    private const int MaxUndoSteps = 50;
    private const int MaxRecentAlerts = 50;
    private const int MaxRepairMessages = 200;
    private static readonly TimeSpan ContextPollInterval = TimeSpan.FromSeconds(5);

    public AppPaths Paths { get; }
    public ConfigStore Store { get; }
    public DiagnosticsLog Log { get; }
    public CrashGuard Guard { get; }
    public DeviceManager DeviceManager { get; }
    public BatteryHealthLog HealthLog { get; }
    public BatteryHistory History { get; }

    public AppConfig Config { get; private set; }
    public bool IsSafeMode => Guard.IsSafeMode;
    public bool IsFullscreen { get; private set; }
    public bool IsForegroundMaximized { get; private set; }

    private readonly AlertEngine _alertEngine = new();
    private readonly SimulatedProvider _simulated = new();
    private readonly LinkedList<string> _undo = new();
    private readonly string _sessionStart;
    private readonly AppConfig? _beforeSafeMode;
    private readonly bool _demoForThisRun;
    private readonly CancellationTokenSource _contextCts = new();

    /// <summary>Guards the fields below, which polling threads and the UI share.</summary>
    private readonly object _lock = new();
    private readonly List<string> _repairMessages = [];
    private readonly List<Alert> _recentAlerts = [];
    private IReadOnlyList<Device> _lastRaised = [];
    private DateTimeOffset? _mutedUntil;

    private volatile AppConfig _live;
    private bool? _appliedAutostart;
    private bool _disposed;

#if WINDOWS
    private TrayCharge.Devices.Windows.WindowsDeviceWatcher? _watcher;
#endif

    /// <summary>Raised on the UI thread after a settings change was applied.</summary>
    public event Action? ConfigChanged;

    /// <summary>Raised on a background thread when the fullscreen or maximized state changed.</summary>
    public event Action? ContextChanged;

    /// <summary>Raised on a background thread when something visible about the devices changed.</summary>
    public event Action? DevicesUpdated;

    public event Action? MuteChanged;
    public event Action<Alert>? AlertRaised;

    public AppController(AppPaths paths, DiagnosticsLog log, CrashGuard guard, bool forceDemo)
    {
        Paths = paths;
        Log = log;
        Guard = guard;
        Store = new ConfigStore(paths);
        Store.SaveFailed += reason => Log.Error("Config", $"The settings could not be saved: {reason}");
        HealthLog = new BatteryHealthLog(paths.LogsDir);
        History = new BatteryHistory(HealthLog);

        var loaded = Store.Load();
        AddRepairMessages(loaded.Messages);
        foreach (var message in loaded.Messages) Log.Info("Config", message);
        Config = loaded.Config;

        if (Guard.IsSafeMode)
        {
            _beforeSafeMode = Config;
            Config = SafeModePolicy.Apply(Config);
            AddRepairMessages(["Safe Mode active: Opaque UI, custom icons disabled, slower polling."]);
        }

        _demoForThisRun = forceDemo && !Config.General.DemoDevices;
        if (_demoForThisRun) Config.General.DemoDevices = true;

        _sessionStart = JsonSerializer.Serialize(Config, ConfigStore.JsonOptions);
        _live = ConfigStore.Clone(Config);

        var providers = ProviderCatalog.Create(log);
        if (Config.General.DemoDevices) providers.Add(_simulated);
        DeviceManager = new DeviceManager(providers, log)
        {
            BasePollMs = Config.General.BasePollMs,
            StaleGracePeriod = StaleGrace(Config),
#if WINDOWS
            IsBatterySaverOn = () => _live.Appearance.Rules.BatterySaverMinimal &&
                                     TrayCharge.Devices.Windows.WindowsContextProbe.IsBatterySaverOn()
#endif
        };
        DeviceManager.DevicesChanged += OnDevicesChanged;

        if (OperatingSystem.IsMacOS()) MacContextProbe.Diagnostics = Log;
    }

    private static TimeSpan StaleGrace(AppConfig config) => TimeSpan.FromMinutes(Math.Max(0, config.General.StaleGraceMinutes));

    public void Start()
    {
        // Persist a valid config early so the first run creates config.json.
        if (!File.Exists(Paths.ConfigPath)) Store.Save(ConfigForSaving());

        // Self-heal a stale login entry (app moved or reinstalled since it was registered).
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

        _ = Task.Run(() => ContextPollLoopAsync(_contextCts.Token));
    }

    // ---------- configuration ----------

    public bool CanUndo => _undo.Count > 0;

    /// <summary>
    /// Changes the config, applies it and makes it undoable. Without <paramref name="newUndoStep"/>
    /// it joins the previous step. Returns false, and does nothing, when the config stays the same.
    /// </summary>
    public bool Edit(Action<AppConfig> change, bool newUndoStep = true)
    {
        var before = JsonSerializer.Serialize(Config, ConfigStore.JsonOptions);
        change(Config);
        if (JsonSerializer.Serialize(Config, ConfigStore.JsonOptions) == before) return false;
        if (newUndoStep) PushUndo(before);
        ApplyConfigLive();
        return true;
    }

    private void PushUndoSnapshot() => PushUndo(JsonSerializer.Serialize(Config, ConfigStore.JsonOptions));

    private void PushUndo(string snapshot)
    {
        if (_undo.Last?.Value == snapshot) return;
        _undo.AddLast(snapshot);
        if (_undo.Count > MaxUndoSteps) _undo.RemoveFirst();
    }

    public void Undo()
    {
        // Skip snapshots of edits that ended up changing nothing.
        var current = JsonSerializer.Serialize(Config, ConfigStore.JsonOptions);
        while (_undo.Last is { } last)
        {
            _undo.RemoveLast();
            if (last.Value == current) continue;
            Restore(last.Value);
            return;
        }
        ConfigChanged?.Invoke();
    }

    public void RevertToSessionStart()
    {
        PushUndoSnapshot();
        Restore(_sessionStart);
    }

    private void Restore(string json)
    {
        if (JsonSerializer.Deserialize<AppConfig>(json, ConfigStore.JsonOptions) is not { } restored) return;
        Config = restored;
        ApplyConfigLive();
    }

    /// <summary>
    /// Runs an import that edits the config in place. When it fails halfway the settings stay as
    /// they were; the returned text is the reason, or null on success.
    /// </summary>
    public string? TryImport(Func<AppConfig, List<string>> import)
    {
        var candidate = ConfigStore.Clone(Config);
        try
        {
            AddRepairMessages(import(candidate));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or NotSupportedException or InvalidOperationException)
        {
            Log.Warn("Import", ex.Message);
            return ex.Message;
        }

        PushUndoSnapshot();
        Config = candidate;
        ApplyConfigLive();
        return null;
    }

    /// <summary>Validates, applies and saves the edited config.</summary>
    public void ApplyConfigLive()
    {
        var repairs = ConfigRepairer.Repair(Config);
        AddRepairMessages(repairs);
        foreach (var repair in repairs) Log.Info("Repair", repair);

        // Once its look was changed by hand, the config no longer shows the named theme.
        if (Config.Appearance.ThemeId is { } themeId &&
            (ThemeLibrary.Find(themeId, Paths.ThemesDir) is not { } theme || !ThemeLibrary.Matches(Config, theme)))
        {
            Config.Appearance.ThemeId = null;
            Config.Appearance.PresetName = ThemeLibrary.EditedName;
        }

        _live = ConfigStore.Clone(Config);
        DeviceManager.BasePollMs = Config.General.BasePollMs;
        DeviceManager.StaleGracePeriod = StaleGrace(Config);
        DeviceManager.SetProvidersEnabled(_simulated, Config.General.DemoDevices);
        ApplyAutostart(Config.General.StartWithOS);

        _ = Store.SaveAsync(ConfigForSaving());
        ConfigChanged?.Invoke();
    }

    /// <summary>
    /// Synced even in safe mode, so that a crash-looping login start can be switched off.
    /// Only touched when the setting changed: this runs for every step of a dragged slider.
    /// </summary>
    private void ApplyAutostart(bool enabled)
    {
        if (_appliedAutostart == enabled) return;
        _appliedAutostart = enabled;
#if WINDOWS
        TrayCharge.Devices.Windows.WindowsStartup.SetEnabled(enabled);
#else
        if (StartupManager.IsSupported) StartupManager.SetEnabled(enabled);
#endif
    }

    /// <summary>The config without the overrides that only apply to this run (safe mode, --demo).</summary>
    private AppConfig ConfigForSaving()
    {
        var config = _beforeSafeMode is { } original ? SafeModePolicy.Restore(Config, original) : ConfigStore.Clone(Config);
        if (_demoForThisRun) config.General.DemoDevices = false;
        return config;
    }

    // ---------- shared lists ----------

    public IReadOnlyList<string> GetRepairMessages()
    {
        lock (_lock) return _repairMessages.ToArray();
    }

    public void AddRepairMessages(IEnumerable<string> messages)
    {
        lock (_lock)
        {
            _repairMessages.AddRange(messages);
            if (_repairMessages.Count > MaxRepairMessages)
                _repairMessages.RemoveRange(0, _repairMessages.Count - MaxRepairMessages);
        }
    }

    /// <summary>The latest alerts, newest first.</summary>
    public IReadOnlyList<Alert> GetRecentAlerts()
    {
        lock (_lock) return _recentAlerts.ToArray();
    }

    public DateTimeOffset? MutedUntil
    {
        get
        {
            lock (_lock) return _mutedUntil > DateTimeOffset.UtcNow ? _mutedUntil : null;
        }
    }

    public bool IsMuted => MutedUntil.HasValue;

    /// <summary>Holds popups back for a while; null ends the mute.</summary>
    public void Mute(TimeSpan? duration)
    {
        lock (_lock) _mutedUntil = DateTimeOffset.UtcNow + duration;
        MuteChanged?.Invoke();
    }

    // ---------- devices ----------

    /// <summary>The known devices with the user's names and categories applied.</summary>
    public IReadOnlyList<Device> GetDevices() => DeviceManager.GetDevices().Select(d => Personalize(d, Config)).ToList();

    /// <summary>The devices the user has not hidden.</summary>
    public IReadOnlyList<Device> GetVisibleDevices() => GetDevices().Where(d => !IsHidden(d.Id)).ToList();

    public bool IsHidden(string deviceId) => Config.Devices.TryGetValue(deviceId, out var settings) && settings.Hidden;

    private static Device Personalize(Device device, AppConfig config)
    {
        if (!config.Devices.TryGetValue(device.Id, out var settings)) return device;
        if (!string.IsNullOrWhiteSpace(settings.Alias)) device = device with { CustomAlias = settings.Alias.Trim() };
        if (DeviceCategoryParsing.TryParse(settings.CategoryOverride, out var category) && category != device.Category)
            device = device with { Category = category };
        return device;
    }

    /// <summary>
    /// The user's groups, or one automatic icon per connected device when there are none.
    /// Devices outside every group can keep their automatic icon as well.
    /// </summary>
    public IReadOnlyList<TrayGroup> GetEffectiveGroups(IReadOnlyList<Device> devices)
    {
        var groups = Config.Groups;
        if (groups.Count > 0 && !Config.Appearance.ShowUngroupedDevices) return groups;

        return groups.Concat(devices
            .Where(d => d.IsConnected && !IsHidden(d.Id) && !groups.Any(g => g.DeviceIds.Contains(d.Id)))
            .Take(MaxAutomaticIcons)
            .Select(d => new TrayGroup
            {
                Id = $"auto-{d.Id}",
                Name = d.DisplayName,
                DeviceIds = [d.Id],
                Layout = GroupLayout.Single,
                Style = Config.Appearance.DefaultStyle,
                ShowPercent = Config.Appearance.DefaultShowPercent,
                UseDeviceIcon = Config.Appearance.DefaultUseDeviceIcon
            }))
            .ToList();
    }

    private void OnDevicesChanged(IReadOnlyList<Device> devices)
    {
        var config = _live;
        var context = new AlertContext(IsFullscreen, IsMuted);
        var raised = new List<Alert>();
        bool changed;

        lock (_lock)
        {
            foreach (var device in devices)
            {
                History.Record(device);
                config.Devices.TryGetValue(device.Id, out var settings);
                if (settings?.MuteAlerts == true) continue;
                raised.AddRange(_alertEngine.Evaluate(Personalize(device, config), config.Alerts, context, settings?.LowThreshold));
            }

            foreach (var alert in raised) _recentAlerts.Insert(0, alert);
            if (_recentAlerts.Count > MaxRecentAlerts) _recentAlerts.RemoveRange(MaxRecentAlerts, _recentAlerts.Count - MaxRecentAlerts);

            // Every provider reports on its own schedule; most reports repeat what is already on screen.
            var visible = devices.Select(d => d with { LastSeen = default }).ToList();
            changed = !visible.SequenceEqual(_lastRaised);
            _lastRaised = visible;
        }

        foreach (var alert in raised)
        {
            Log.Info("Alert", $"[{alert.Level}/{alert.Delivery}] {alert.Message}");
            AlertRaised?.Invoke(alert);
        }

        if (changed) DevicesUpdated?.Invoke();
    }

    // ---------- desktop context ----------

    private async Task ContextPollLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (UsesContext(_live)) UpdateContext();
                await Task.Delay(ContextPollInterval, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                Log.Warn("Context", ex.Message);
            }
        }
    }

    /// <summary>On Linux every probe starts helper processes, so it only runs while a setting needs it.</summary>
    private static bool UsesContext(AppConfig config)
    {
        var rules = config.Appearance.Rules;
        return config.Alerts.SuppressInFullscreen || rules.HideIconsInFullscreen || rules.DimInFullscreen || rules.MaximizedOpacity < 1;
    }

    private void UpdateContext()
    {
        // Null means the state cannot be determined (Wayland, missing xprop, no window server):
        // keep the last known one.
        bool? fullscreen = null, maximized = null;
#if WINDOWS
        fullscreen = TrayCharge.Devices.Windows.WindowsContextProbe.IsFullscreenActive();
        maximized = TrayCharge.Devices.Windows.WindowsContextProbe.IsForegroundMaximized();
#else
        if (OperatingSystem.IsLinux())
            (fullscreen, maximized) = (LinuxContextProbe.IsFullscreenActive(), LinuxContextProbe.IsForegroundMaximized());
        else if (OperatingSystem.IsMacOS())
            (fullscreen, maximized) = (MacContextProbe.IsFullscreenActive(), MacContextProbe.IsForegroundMaximized());
#endif
        var (isFullscreen, isMaximized) = (fullscreen ?? IsFullscreen, maximized ?? IsForegroundMaximized);
        if (isFullscreen == IsFullscreen && isMaximized == IsForegroundMaximized) return;
        IsFullscreen = isFullscreen;
        IsForegroundMaximized = isMaximized;
        ContextChanged?.Invoke();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _contextCts.Cancel();
#if WINDOWS
        _watcher?.Dispose();
#endif
        DeviceManager.DevicesChanged -= OnDevicesChanged;
        DeviceManager.Dispose();
        Store.Flush();
    }
}
