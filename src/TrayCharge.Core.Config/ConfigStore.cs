using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace TrayCharge.Core.Config;

public sealed record ConfigLoadResult(
    AppConfig Config,
    string SourceFile,
    bool RolledBack,
    string? PreservedCorruptPath,
    List<string> Messages);

public sealed class ConfigStore
{
    public const int BackupCount = 3;

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        PropertyNameCaseInsensitive = true
    };

    private readonly AppPaths _paths;
    private readonly SemaphoreSlim _saveLock = new(1, 1);
    private readonly object _pendingLock = new();
    private CancellationTokenSource? _debounceCts;
    private string? _pendingJson;

    /// <summary>Raised when a debounced save could not be written, with the reason. The next save or flush tries again.</summary>
    public event Action<string>? SaveFailed;

    public ConfigStore(AppPaths paths)
    {
        _paths = paths;
    }

    public ConfigLoadResult Load(
        Func<string, bool>? fileExists = null,
        Func<string, bool>? fontExists = null,
        ISet<string>? knownDeviceIds = null)
    {
        _paths.EnsureDirectories();
        var messages = new List<string>();
        string? corruptCopy = null;

        var candidates = new List<(string path, bool isPrimary)>
        {
            (_paths.ConfigPath, true),
        };
        for (var i = 1; i <= BackupCount; i++)
            candidates.Add((_paths.BackupPath(i), false));

        foreach (var (path, isPrimary) in candidates)
        {
            if (!File.Exists(path)) continue;

            try
            {
                var raw = File.ReadAllText(path);
                if (string.IsNullOrWhiteSpace(raw))
                    throw new JsonException("Config file is empty.");

                var node = JsonNode.Parse(raw) as JsonObject
                    ?? throw new JsonException("Config root must be a JSON object.");

                var migMessages = ConfigMigrator.Migrate(node);
                messages.AddRange(migMessages);

                var cfg = node.Deserialize<AppConfig>(JsonOptions)
                    ?? throw new JsonException("Deserialized config was null.");

                var repairMessages = ConfigRepairer.Repair(cfg, fileExists, fontExists, knownDeviceIds);
                messages.AddRange(repairMessages);

                if (!isPrimary)
                {
                    messages.Insert(0, $"Rolled back to backup '{Path.GetFileName(path)}'.");
                }

                return new ConfigLoadResult(cfg, path, RolledBack: !isPrimary, corruptCopy, messages);
            }
            catch (Exception ex)
            {
                messages.Add($"Failed to load '{Path.GetFileName(path)}': {ex.Message}");
                if (isPrimary)
                {
                    corruptCopy = PreserveCorruptFile(path);
                    if (corruptCopy is not null)
                        messages.Add($"Preserved corrupt config as '{Path.GetFileName(corruptCopy)}'.");
                }
            }
        }

        var defaults = new AppConfig();
        messages.Add("No valid config found; loaded defaults.");
        return new ConfigLoadResult(defaults, "defaults", RolledBack: corruptCopy is not null, corruptCopy, messages);
    }

    public void Save(AppConfig config)
    {
        _saveLock.Wait();
        try
        {
            SaveCore(config);
        }
        finally
        {
            _saveLock.Release();
        }
    }

    public async Task SaveAsync(AppConfig config, int debounceMs = 500, CancellationToken ct = default)
    {
        // Serialize on the caller's thread: the config is mutated by the UI, so reading
        // it later from the thread pool could observe a half-applied edit.
        var snapshot = JsonSerializer.Serialize(config, JsonOptions);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        lock (_pendingLock)
        {
            _debounceCts?.Cancel();
            _debounceCts = cts;
            _pendingJson = snapshot;
        }

        try
        {
            if (debounceMs > 0)
                await Task.Delay(debounceMs, cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return; // superseded by a newer save (or flushed)
        }
        finally
        {
            lock (_pendingLock)
            {
                if (ReferenceEquals(_debounceCts, cts)) _debounceCts = null;
            }
        }

        FlushPending();
    }

    /// <summary>
    /// Writes a debounced save that has not reached the disk yet. Call before the
    /// process exits, otherwise edits made in the last moments would be lost.
    /// </summary>
    public void Flush()
    {
        lock (_pendingLock)
        {
            _debounceCts?.Cancel();
            _debounceCts = null;
        }
        FlushPending();
    }

    private void FlushPending()
    {
        string? failure = null;
        _saveLock.Wait();
        try
        {
            string? json;
            lock (_pendingLock)
            {
                json = _pendingJson;
                _pendingJson = null;
            }
            try
            {
                if (json is not null) SaveJsonCore(json);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                lock (_pendingLock) _pendingJson ??= json; // unless a newer one is waiting already
                failure = ex.Message;
            }
        }
        finally
        {
            _saveLock.Release();
        }
        if (failure is not null) SaveFailed?.Invoke(failure);
    }

    private void SaveCore(AppConfig config)
    {
        var json = JsonSerializer.Serialize(config, JsonOptions);
        SaveJsonCore(json);
    }

    private void SaveJsonCore(string json)
    {
        _paths.EnsureDirectories();

        // An identical file needs no write, and must not push a useful backup out of the rotation.
        if (File.Exists(_paths.ConfigPath) && File.ReadAllText(_paths.ConfigPath) == json)
            return;

        // Rotate backups: bak.2 -> bak.3, bak.1 -> bak.2, config -> bak.1
        for (var i = BackupCount; i >= 2; i--)
        {
            var src = _paths.BackupPath(i - 1);
            var dst = _paths.BackupPath(i);
            if (File.Exists(src))
                File.Move(src, dst, overwrite: true);
        }

        if (File.Exists(_paths.ConfigPath))
        {
            File.Copy(_paths.ConfigPath, _paths.BackupPath(1), overwrite: true);
        }

        // Write temp file with Flush(true), then atomically replace config.json
        var tmp = _paths.ConfigTempPath;
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var sw = new StreamWriter(fs))
        {
            sw.Write(json);
            sw.Flush();
            fs.Flush(true);
        }

        File.Move(tmp, _paths.ConfigPath, overwrite: true);
    }

    private string? PreserveCorruptFile(string path)
    {
        try
        {
            var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff");
            var dest = Path.Combine(_paths.RootDir, $"config.corrupt-{stamp}.json");
            File.Copy(path, dest, overwrite: true);
            return dest;
        }
        catch
        {
            return null;
        }
    }

    public static AppConfig Clone(AppConfig config)
    {
        var json = JsonSerializer.Serialize(config, JsonOptions);
        return JsonSerializer.Deserialize<AppConfig>(json, JsonOptions) ?? new AppConfig();
    }
}
