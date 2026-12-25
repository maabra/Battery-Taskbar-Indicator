namespace TrayCharge.Core.Devices;

public sealed class DeviceManager : IDisposable
{
    private readonly List<IDeviceProvider> _providers;
    private readonly DiagnosticsLog _log;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Dictionary<string, Device> _devices = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<Device>> _providerSnapshots = new(StringComparer.Ordinal);
    private readonly Dictionary<string, WorkerState> _workers = new(StringComparer.Ordinal);
    private readonly object _lock = new();

    private const int MaxFailuresBeforeDrop = 3;

    private CancellationTokenSource? _masterCts;
    private Task? _watchdogTask;
    private volatile bool _paused;
    private bool _disposed;

    public int BasePollMs { get; set; } = 30_000;
    public TimeSpan StaleGracePeriod { get; set; } = TimeSpan.FromMinutes(30);
    public TimeSpan PollTimeout { get; set; } = TimeSpan.FromSeconds(10);
    public TimeSpan WatchdogInterval { get; set; } = TimeSpan.FromSeconds(5);
    public Func<bool>? IsBatterySaverOn { get; set; }

    public event Action<IReadOnlyList<Device>>? DevicesChanged;

    public IReadOnlyList<IDeviceProvider> Providers => _providers;

    public DeviceManager(
        IEnumerable<IDeviceProvider> providers,
        DiagnosticsLog log,
        Func<DateTimeOffset>? clock = null)
    {
        _providers = providers.ToList();
        _log = log;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);

        foreach (var p in _providers)
        {
            p.HotplugHint += OnHotplugHint;
        }
    }

    public IReadOnlyList<Device> GetDevices()
    {
        lock (_lock)
        {
            return _devices.Values
                .OrderByDescending(d => d.IsConnected)
                .ThenBy(d => d.Category)
                .ThenBy(d => d.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    public bool IsPaused => _paused;

    public void Pause()
    {
        _paused = true;
        _log.Info("DeviceManager", "Monitoring paused.");
    }

    public void Resume()
    {
        _paused = false;
        _log.Info("DeviceManager", "Monitoring resumed.");
        ForceRefresh();
    }

    public void Start()
    {
        if (_masterCts is not null) return;
        _masterCts = new CancellationTokenSource();

        foreach (var provider in _providers)
        {
            if (!provider.IsSupported)
            {
                _log.Info("DeviceManager", $"Provider '{provider.Name}' not supported on this OS; skipped.");
                continue;
            }
            _log.Info("DeviceManager", $"Starting worker for provider '{provider.Name}'.");
            StartWorker(provider);
        }

        _watchdogTask = Task.Run(() => WatchdogLoopAsync(_masterCts.Token));
    }

    public void ForceRefresh()
    {
        lock (_lock)
        {
            foreach (var w in _workers.Values)
            {
                w.TriggerRefresh();
            }
        }
    }

    public void OnSystemWake()
    {
        _log.Info("DeviceManager", "System wake detected; resetting all providers and refreshing.");
        IDeviceProvider[] providers;
        lock (_lock) providers = [.. _providers];
        foreach (var p in providers)
        {
            try { p.Reset(); }
            catch (Exception ex) { _log.Warn(p.Name, $"Reset failed on wake: {ex.Message}"); }
        }
        ForceRefresh();
    }

    public void SetProvidersEnabled(IDeviceProvider provider, bool enabled)
    {
        IReadOnlyList<Device>? changed = null;
        lock (_lock)
        {
            if (enabled)
            {
                if (!_providers.Contains(provider))
                {
                    _providers.Add(provider);
                    provider.HotplugHint += OnHotplugHint;
                }
                if (_masterCts is not null && !_workers.ContainsKey(provider.Name) && provider.IsSupported)
                    StartWorker(provider);
            }
            else
            {
                if (_workers.Remove(provider.Name, out var w))
                    w.Cancel();
                if (!_providerSnapshots.Remove(provider.Name, out var removed)) return;

                // Turned off on purpose: its devices go away now instead of lingering as offline.
                foreach (var d in removed) _devices.Remove(d.Id);
                changed = RebuildMergedDevicesLocked();
            }
        }
        if (changed is not null) RaiseDevicesChanged(changed);
    }

    /// <summary>
    /// Runs a single synchronous poll cycle across all supported providers (useful for tests/CLI).
    /// </summary>
    public async Task PollAllOnceAsync(CancellationToken ct = default)
    {
        foreach (var provider in _providers)
        {
            if (!provider.IsSupported) continue;
            try
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
                linked.CancelAfter(PollTimeout);
                var result = await provider.PollAsync(linked.Token).ConfigureAwait(false);
                lock (_lock)
                {
                    _providerSnapshots[provider.Name] = result.ToList();
                }
            }
            catch (Exception ex)
            {
                _log.Warn(provider.Name, $"Poll error: {ex.Message}");
            }
        }

        IReadOnlyList<Device> snapshot;
        lock (_lock)
        {
            snapshot = RebuildMergedDevicesLocked();
        }
        DevicesChanged?.Invoke(snapshot);
    }

    private void StartWorker(IDeviceProvider provider)
    {
        var masterToken = _masterCts!.Token;
        var state = new WorkerState(provider, _clock());
        lock (_lock)
        {
            _workers[provider.Name] = state;
        }
        state.Task = Task.Run(() => WorkerLoopAsync(state, masterToken));
    }

    private async Task WorkerLoopAsync(WorkerState state, CancellationToken masterToken)
    {
        var provider = state.Provider;
        using var workerCts = CancellationTokenSource.CreateLinkedTokenSource(masterToken, state.Cts.Token);
        var ct = workerCts.Token;

        while (!ct.IsCancellationRequested)
        {
            if (!_paused)
            {
                state.LastPollStarted = _clock();
                state.IsPolling = true;
                try
                {
                    using var pollCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    pollCts.CancelAfter(PollTimeout);
                    var list = await provider.PollAsync(pollCts.Token).ConfigureAwait(false);
                    state.LastCompleted = _clock();
                    state.IsPolling = false;
                    state.ConsecutiveFailures = 0;

                    if (list.Count != state.LastCount)
                    {
                        state.LastCount = list.Count;
                        _log.Info(provider.Name, $"{provider.Name}: {list.Count} device(s)");
                    }

                    IReadOnlyList<Device> merged;
                    lock (_lock)
                    {
                        if (ct.IsCancellationRequested) break; // disabled or replaced while polling
                        _providerSnapshots[provider.Name] = list.ToList();
                        merged = RebuildMergedDevicesLocked();
                    }

                    RaiseDevicesChanged(merged);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    state.IsPolling = false;
                    state.LastCompleted = _clock();
                    state.ConsecutiveFailures++;
                    if (state.ConsecutiveFailures <= MaxFailuresBeforeDrop)
                        _log.Warn(provider.Name, $"Worker poll failed: {ex.Message}");

                    // One failed poll keeps the last reading; a provider that keeps failing must
                    // not present an old level as current.
                    if (state.ConsecutiveFailures == MaxFailuresBeforeDrop)
                    {
                        IReadOnlyList<Device> remaining;
                        lock (_lock)
                        {
                            _providerSnapshots.Remove(provider.Name);
                            remaining = RebuildMergedDevicesLocked();
                        }
                        RaiseDevicesChanged(remaining);
                    }
                }
            }
            else
            {
                state.LastCompleted = _clock();
            }

            var intervalMs = ComputeAdaptiveIntervalMs();
            try
            {
                await state.WaitForNextCycleAsync(intervalMs, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task WatchdogLoopAsync(CancellationToken ct)
    {
        var maxStuck = TimeSpan.FromTicks(PollTimeout.Ticks * 3);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(WatchdogInterval, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            List<WorkerState> toRestart = new();
            var now = _clock();

            lock (_lock)
            {
                // Prune expired stale devices periodically
                var beforeCount = _devices.Count;
                PruneStaleLocked(now);
                if (_devices.Count != beforeCount)
                {
                    var snap = GetDevicesUnsafe();
                    _ = Task.Run(() => RaiseDevicesChanged(snap));
                }

                foreach (var w in _workers.Values)
                {
                    if (w.IsPolling && (now - w.LastPollStarted) > maxStuck)
                    {
                        toRestart.Add(w);
                    }
                }
            }

            foreach (var w in toRestart)
            {
                _log.Warn("Watchdog", $"Provider '{w.Provider.Name}' hung for >{maxStuck.TotalSeconds:0.#}s; cancelling, resetting, and restarting worker.");
                w.Cancel();
                try { w.Provider.Reset(); }
                catch (Exception ex) { _log.Warn(w.Provider.Name, $"Reset failed during watchdog restart: {ex.Message}"); }

                if (!ct.IsCancellationRequested)
                    StartWorker(w.Provider);
            }
        }
    }

    private int ComputeAdaptiveIntervalMs()
    {
        var baseMs = Math.Clamp(BasePollMs, 5_000, 600_000);
        IReadOnlyList<Device> current;
        lock (_lock)
        {
            current = _devices.Values.Where(d => d.IsConnected).ToList();
        }

        var anyUrgent = current.Any(d =>
            d.ChargingState == ChargingState.Charging ||
            (d.BatteryPct.HasValue && d.BatteryPct.Value < 20));

        var allFullOrSaver = (IsBatterySaverOn?.Invoke() ?? false) ||
            (current.Count > 0 && current.All(d => d.ChargingState == ChargingState.Full || d.BatteryPct >= 98));

        double factor = anyUrgent ? 0.5 : (allFullOrSaver ? 2.0 : 1.0);
        return Math.Clamp((int)(baseMs * factor), 5_000, 600_000);
    }

    private IReadOnlyList<Device> RebuildMergedDevicesLocked()
    {
        var now = _clock();
        var liveIds = new HashSet<string>(StringComparer.Ordinal);
        var duplicateIds = new HashSet<string>(StringComparer.Ordinal);
        // Device name -> (first provider that claimed it, device Id). The category is not part
        // of the key: providers guess it with different quality for the same physical device.
        var nameOwners = new Dictionary<string, (string Provider, string Id)>(StringComparer.OrdinalIgnoreCase);

        foreach (var provider in _providers)
        {
            if (!_providerSnapshots.TryGetValue(provider.Name, out var list)) continue;
            foreach (var d in list)
            {
                if (liveIds.Contains(d.Id))
                {
                    // Same Id from a second provider: only fill gaps.
                    if (_devices.TryGetValue(d.Id, out var known)) _devices[d.Id] = FillGaps(known, d, now);
                    continue;
                }

                var nameKey = d.Name.Trim();
                if (nameOwners.TryGetValue(nameKey, out var owner) && owner.Provider != provider.Name)
                {
                    // Cross-provider duplicate (same physical device seen by two providers):
                    // keep the first Id for settings stability and merge the better data in.
                    if (_devices.TryGetValue(owner.Id, out var first)) _devices[owner.Id] = FillGaps(first, d, now);
                    duplicateIds.Add(d.Id);
                    continue;
                }

                // Two same-named devices from one provider (identical pads) keep distinct Ids.
                nameOwners.TryAdd(nameKey, (provider.Name, d.Id));
                liveIds.Add(d.Id);
                _devices[d.Id] = d with { IsConnected = true, LastSeen = now };
            }
        }

        // A lower-priority provider may have answered first and registered the device under its
        // own Id; drop that entry now that the preferred provider owns the device.
        foreach (var id in duplicateIds)
            if (!liveIds.Contains(id)) _devices.Remove(id);

        // Mark devices missing from all active snapshots as disconnected (stale retention)
        foreach (var key in _devices.Keys.ToList())
        {
            if (!liveIds.Contains(key))
            {
                var existing = _devices[key];
                if (existing.IsConnected)
                {
                    _devices[key] = existing with { IsConnected = false };
                }
            }
        }

        PruneStaleLocked(now);
        return GetDevicesUnsafe();
    }

    /// <summary>
    /// Merges a second provider's view of the same device. A reading that carries a level
    /// replaces one that does not (e.g. XInput without battery info); otherwise only the
    /// fields the first provider could not determine are taken over.
    /// </summary>
    private static Device FillGaps(Device first, Device other, DateTimeOffset now)
    {
        if (first.BatteryPct is null && other.BatteryPct.HasValue)
        {
            return other with
            {
                Id = first.Id,
                Category = other.Category == DeviceCategory.Other ? first.Category : other.Category,
                IsConnected = true,
                LastSeen = now
            };
        }

        return first with
        {
            Category = first.Category == DeviceCategory.Other ? other.Category : first.Category,
            ChargingState = first.ChargingState == ChargingState.Unknown ? other.ChargingState : first.ChargingState,
            TimeRemaining = first.TimeRemaining ?? other.TimeRemaining,
            VoltageMv = first.VoltageMv ?? other.VoltageMv,
            Rssi = first.Rssi ?? other.Rssi
        };
    }

    private void PruneStaleLocked(DateTimeOffset now)
    {
        foreach (var key in _devices.Keys.ToList())
        {
            var d = _devices[key];
            if (!d.IsConnected && (now - d.LastSeen) > StaleGracePeriod)
            {
                _devices.Remove(key);
            }
        }
    }

    private IReadOnlyList<Device> GetDevicesUnsafe()
        => _devices.Values
            .OrderByDescending(d => d.IsConnected)
            .ThenBy(d => d.Category)
            .ThenBy(d => d.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>A failing subscriber must not be mistaken for a failing provider.</summary>
    private void RaiseDevicesChanged(IReadOnlyList<Device> devices)
    {
        if (_disposed) return;
        try { DevicesChanged?.Invoke(devices); }
        catch (Exception ex) { _log.Error("DeviceManager", $"Device update handler failed: {ex}"); }
    }

    private void OnHotplugHint()
    {
        _log.Info("DeviceManager", "Hotplug event received; triggering immediate refresh.");
        ForceRefresh();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _masterCts?.Cancel(); // stop the polls before their providers go away
        foreach (var p in _providers)
        {
            p.HotplugHint -= OnHotplugHint;
            try { (p as IDisposable)?.Dispose(); }
            catch (Exception ex) { _log.Warn(p.Name, $"Dispose failed: {ex.Message}"); }
        }
        lock (_lock)
        {
            foreach (var w in _workers.Values) w.Cancel();
            _workers.Clear();
        }
        _masterCts?.Dispose();
    }

    private sealed class WorkerState
    {
        public IDeviceProvider Provider { get; }
        public CancellationTokenSource Cts { get; } = new();
        public Task? Task { get; set; }
        public DateTimeOffset LastPollStarted { get; set; }
        public DateTimeOffset LastCompleted { get; set; }
        public volatile bool IsPolling;
        public int LastCount = -1;
        public int ConsecutiveFailures;

        private readonly SemaphoreSlim _wakeSignal = new(0, 1);

        public WorkerState(IDeviceProvider provider, DateTimeOffset now)
        {
            Provider = provider;
            LastCompleted = now;
            LastPollStarted = now;
        }

        public void TriggerRefresh()
        {
            if (_wakeSignal.CurrentCount == 0)
            {
                try { _wakeSignal.Release(); } catch (SemaphoreFullException) { }
            }
        }

        public Task WaitForNextCycleAsync(int intervalMs, CancellationToken ct)
            => _wakeSignal.WaitAsync(intervalMs, ct);

        public void Cancel()
        {
            try { Cts.Cancel(); } catch { }
            TriggerRefresh();
        }
    }
}
