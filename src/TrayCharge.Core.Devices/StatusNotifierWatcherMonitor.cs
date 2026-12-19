namespace TrayCharge.Core.Devices;

/// <summary>
/// Pure state machine that detects when the Linux tray host (StatusNotifierWatcher,
/// i.e. the desktop panel / shell) has gone away and come back. A restart means
/// every StatusNotifierItem we exported was unregistered, so the app must
/// re-export its tray icons. Unit-testable without D-Bus.
/// </summary>
public sealed class WatcherRestartDetector
{
    private enum State
    {
        /// <summary>Never observed the watcher yet; a first "owned" sighting is not a restart.</summary>
        NeverSeen,
        /// <summary>The watcher service is currently owned; our items should be registered.</summary>
        Owned,
        /// <summary>The watcher service disappeared; our exported items are gone.</summary>
        Lost
    }

    private State _state = State.NeverSeen;

    /// <summary>
    /// Feeds the current watcher-ownership state. Returns true exactly once per
    /// restart: on the first "owned" observation after an "unowned" observation.
    /// The very first observation never counts as a restart, even when the
    /// watcher is already up (nothing had been unregistered for us yet).
    /// </summary>
    public bool Update(bool isOwned)
    {
        switch (_state)
        {
            case State.Owned when !isOwned:
                _state = State.Lost;
                return false;
            case State.Lost when isOwned:
                _state = State.Owned;
                return true;
            default:
                // (NeverSeen, owned), (NeverSeen, unowned), (Owned, owned), (Lost, unowned):
                // stay put or arm the restart flag without signalling a restart.
                _state = isOwned ? State.Owned : _state == State.Lost ? State.Lost : State.NeverSeen;
                return false;
        }
    }

    /// <summary>Resets all state (e.g. after a failed reconnect).</summary>
    public void Reset() => _state = State.NeverSeen;
}

/// <summary>
/// Linux tray-recovery watchdog: polls whether the StatusNotifierWatcher service
/// (owned by the desktop panel/shell) still exists on the system bus. When the
/// panel restarts, every exported StatusNotifierItem is lost, so <see cref="WatcherRestarted"/>
/// lets the app re-export its tray icons. Mirrors the Windows ShellWatcher pattern.
/// Only meaningful on Linux; Start() is a no-op elsewhere.
/// </summary>
public sealed class StatusNotifierWatcherMonitor : IDisposable
{
    private const string WatcherServiceName = "org.kde.StatusNotifierWatcher";
    private const string DefaultSystemBusAddress = "unix:path=/run/dbus/system_bus_socket";
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(15);

    private readonly WatcherRestartDetector _detector = new();
    private CancellationTokenSource? _cts;

    /// <summary>Raised on the UI-agnostic monitor thread when the watcher came back after disappearing.</summary>
    public event Action? WatcherRestarted;

    public void Start()
    {
        if (_cts is not null) return;
        _cts = new CancellationTokenSource();
        _ = Task.Run(() => RunAsync(_cts.Token));
    }

    private async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var address = Environment.GetEnvironmentVariable("DBUS_SYSTEM_BUS_ADDRESS");
                if (string.IsNullOrWhiteSpace(address)) address = DefaultSystemBusAddress;
                using var connection = new Tmds.DBus.Protocol.DBusConnection(address);
                await connection.ConnectAsync().ConfigureAwait(false);

                while (!ct.IsCancellationRequested)
                {
                    var owned = await NameHasOwnerAsync(connection, WatcherServiceName).ConfigureAwait(false);
                    if (owned is { } value && _detector.Update(value))
                        WatcherRestarted?.Invoke();
                    await Task.Delay(PollInterval, ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch
            {
                // Bus unreachable or UPower/panel not ready: back off and retry.
            }

            try { await Task.Delay(ReconnectDelay, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
    }

    // Not async: the pooled MessageWriter/MessageBuffer are ref structs and cannot span an await.
    private static Task<bool?> NameHasOwnerAsync(Tmds.DBus.Protocol.DBusConnection connection, string name)
    {
        var writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(
            destination: "org.freedesktop.DBus",
            path: "/org/freedesktop/DBus",
            @interface: "org.freedesktop.DBus",
            signature: "s",
            member: "NameHasOwner");
        writer.WriteString(name);

        return connection.CallMethodAsync(writer.CreateMessage(), static (Tmds.DBus.Protocol.Message reply, object? _) =>
            (bool?)reply.GetBodyReader().ReadBool());
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _cts = null;
    }
}
