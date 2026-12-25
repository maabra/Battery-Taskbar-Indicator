namespace TrayCharge.Core.Devices;

public sealed record LogEntry(DateTimeOffset Timestamp, string Level, string Source, string Message)
{
    public override string ToString() => $"{Timestamp:HH:mm:ss} [{Level}] {Source}: {Message}";
}

/// <summary>
/// Thread-safe ring-buffer diagnostics log used by the raw debug inspector UI and file logger.
/// </summary>
public sealed class DiagnosticsLog
{
    /// <summary>The log file is rotated once to *.1 at this size.</summary>
    public const long MaxFileBytes = 1_024 * 1_024;

    private readonly int _capacity;
    private readonly Queue<LogEntry> _entries = new();
    private readonly object _lock = new();
    private readonly string? _logFilePath;

    public event Action<LogEntry>? EntryAdded;

    public DiagnosticsLog(int capacity = 500, string? logFilePath = null)
    {
        _capacity = Math.Max(50, capacity);
        _logFilePath = logFilePath;
    }

    public void Info(string source, string message) => Write("INFO", source, message);
    public void Warn(string source, string message) => Write("WARN", source, message);
    public void Error(string source, string message) => Write("ERR", source, message);

    public void Write(string level, string source, string message)
    {
        var entry = new LogEntry(DateTimeOffset.Now, level, source, message);
        lock (_lock)
        {
            _entries.Enqueue(entry);
            while (_entries.Count > _capacity)
                _entries.Dequeue();

            if (!string.IsNullOrEmpty(_logFilePath))
            {
                try
                {
                    var dir = Path.GetDirectoryName(_logFilePath);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    if (File.Exists(_logFilePath) && new FileInfo(_logFilePath).Length >= MaxFileBytes)
                        File.Move(_logFilePath, _logFilePath + ".1", overwrite: true);
                    File.AppendAllText(_logFilePath, $"{entry.Timestamp:yyyy-MM-dd} {entry}{Environment.NewLine}");
                }
                catch
                {
                    // Never crash on logging failure.
                }
            }
        }

        EntryAdded?.Invoke(entry);
    }

    public IReadOnlyList<LogEntry> Snapshot()
    {
        lock (_lock)
        {
            return _entries.ToArray();
        }
    }
}
