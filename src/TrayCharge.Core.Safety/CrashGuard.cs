using System.Text.Json;
using TrayCharge.Core.Config;

namespace TrayCharge.Core.Safety;

public sealed class CrashGuard
{
    public const int CrashThreshold = 3;
    public static readonly TimeSpan CrashWindow = TimeSpan.FromSeconds(60);

    private readonly string _crashFilePath;
    private readonly Func<DateTimeOffset> _clock;

    public bool IsSafeMode { get; private set; }
    public int RecentStartCount { get; private set; }

    public CrashGuard(string crashFilePath, Func<DateTimeOffset>? clock = null)
    {
        _crashFilePath = crashFilePath;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public bool RecordStart(bool forceSafeMode = false)
    {
        var now = _clock();
        var timestamps = LoadTimestamps();
        timestamps.RemoveAll(t => (now - t) > CrashWindow);
        timestamps.Add(now);
        SaveTimestamps(timestamps);

        RecentStartCount = timestamps.Count;
        IsSafeMode = forceSafeMode || timestamps.Count >= CrashThreshold;
        return IsSafeMode;
    }

    public void MarkCleanExit()
    {
        try
        {
            if (File.Exists(_crashFilePath))
                File.Delete(_crashFilePath);
        }
        catch { }
    }

    public void Recover()
    {
        MarkCleanExit();
        IsSafeMode = false;
        RecentStartCount = 0;
    }

    public static void HookGlobalExceptions(Action<string, Exception> logHandler)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
                logHandler("UnhandledException", ex);
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            logHandler("UnobservedTaskException", e.Exception);
            e.SetObserved();
        };
    }

    private List<DateTimeOffset> LoadTimestamps()
    {
        try
        {
            if (!File.Exists(_crashFilePath)) return new();
            var json = File.ReadAllText(_crashFilePath);
            return JsonSerializer.Deserialize<List<DateTimeOffset>>(json) ?? new();
        }
        catch
        {
            return new();
        }
    }

    private void SaveTimestamps(List<DateTimeOffset> timestamps)
    {
        try
        {
            var dir = Path.GetDirectoryName(_crashFilePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(_crashFilePath, JsonSerializer.Serialize(timestamps));
        }
        catch { }
    }
}

public static class SafeModePolicy
{
    public static AppConfig Apply(AppConfig source)
    {
        var copy = ConfigStore.Clone(source);
        copy.Appearance.Material = WindowMaterial.Opaque;
        copy.Appearance.AnimateCharging = false;
        copy.Appearance.GlowStrength = 0;
        copy.General.BasePollMs = Math.Max(copy.General.BasePollMs, 120_000);

        foreach (var ds in copy.Devices.Values)
            ds.CustomIconPath = null;
        foreach (var g in copy.Groups)
            g.CustomIconPath = null;

        return copy;
    }

    /// <summary>
    /// Undoes <see cref="Apply"/> for persistence: every value that still holds the safe-mode
    /// override goes back to what the user had configured, so a crash loop never overwrites
    /// their icons, material or polling interval. Values edited during safe mode are kept.
    /// </summary>
    public static AppConfig Restore(AppConfig current, AppConfig original)
    {
        var overridden = Apply(original);
        var copy = ConfigStore.Clone(current);

        if (copy.Appearance.Material == overridden.Appearance.Material)
            copy.Appearance.Material = original.Appearance.Material;
        if (copy.Appearance.AnimateCharging == overridden.Appearance.AnimateCharging)
            copy.Appearance.AnimateCharging = original.Appearance.AnimateCharging;
        if (copy.Appearance.GlowStrength.Equals(overridden.Appearance.GlowStrength))
            copy.Appearance.GlowStrength = original.Appearance.GlowStrength;
        if (copy.General.BasePollMs == overridden.General.BasePollMs)
            copy.General.BasePollMs = original.General.BasePollMs;

        foreach (var (id, ds) in copy.Devices)
            if (ds.CustomIconPath is null && original.Devices.TryGetValue(id, out var o))
                ds.CustomIconPath = o.CustomIconPath;
        foreach (var g in copy.Groups)
            g.CustomIconPath ??= original.Groups.FirstOrDefault(o => o.Id == g.Id)?.CustomIconPath;

        return copy;
    }
}
