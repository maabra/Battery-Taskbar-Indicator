using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using TrayCharge.Core.Devices;

namespace TrayCharge.App;

/// <summary>
/// Keeps one TrayCharge per user session. A second launch asks the running one to show its
/// settings, which is also the way back in when the desktop has no tray to click on.
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    private const string ShowSettingsMessage = "show-settings";
    private const int ConnectTimeoutMs = 2_000;

    private readonly DiagnosticsLog _log;
    private readonly CancellationTokenSource _cts = new();
    private Mutex? _mutex;

    public event Action? ShowSettingsRequested;

    private SingleInstance(Mutex mutex, DiagnosticsLog log)
    {
        _mutex = mutex;
        _log = log;
    }

    /// <summary>Returns null when another instance is already running. Release on the same thread.</summary>
    public static SingleInstance? TryAcquire(DiagnosticsLog log)
    {
        var mutex = new Mutex(initiallyOwned: true, "TrayCharge.SingleInstance", out var isFirst);
        if (isFirst) return new SingleInstance(mutex, log);
        mutex.Dispose();
        return null;
    }

    /// <summary>Asks the running instance to show its settings window.</summary>
    public static bool SignalShowSettings()
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(ConnectTimeoutMs);
            pipe.Write(Encoding.UTF8.GetBytes(ShowSettingsMessage));
            return true;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public void StartListening() => _ = Task.Run(() => ListenAsync(_cts.Token));

    private async Task ListenAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(PipeName, PipeDirection.In, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);

                using var readTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                readTimeout.CancelAfter(ConnectTimeoutMs);
                var buffer = new byte[64];
                var read = await pipe.ReadAtLeastAsync(buffer, ShowSettingsMessage.Length, throwOnEndOfStream: false, readTimeout.Token).ConfigureAwait(false);
                if (Encoding.UTF8.GetString(buffer, 0, read) == ShowSettingsMessage) ShowSettingsRequested?.Invoke();
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _log.Info("SingleInstance", $"Listener restarted: {ex.Message}");
                try { await Task.Delay(1_000, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { return; }
            }
        }
    }

    // Pipe names are machine-wide on Windows and files in a shared temp folder on Unix.
    private static string PipeName { get; } = "TrayCharge-" +
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{Environment.UserDomainName}\\{Environment.UserName}")))[..16];

    public void Dispose()
    {
        _cts.Cancel();
        if (_mutex is null) return;
        _mutex.ReleaseMutex();
        _mutex.Dispose();
        _mutex = null;
    }
}
