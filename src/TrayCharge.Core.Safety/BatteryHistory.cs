using TrayCharge.Core.Devices;

namespace TrayCharge.Core.Safety;

/// <summary>A time-left estimate; <see cref="ToFull"/> tells which end it counts down to.</summary>
public readonly record struct BatteryEstimate(TimeSpan Remaining, bool ToFull);

/// <summary>
/// In-memory view of recent battery readings, seeded from <see cref="BatteryHealthLog"/>.
/// Provides the data behind the history graph and the time-left estimates.
/// </summary>
public sealed class BatteryHistory
{
    public static readonly TimeSpan Retention = TimeSpan.FromDays(7);

    /// <summary>Longer silences mean the device was off or the app closed; that time is not usage.</summary>
    public static readonly TimeSpan MaxGap = BatteryHealthLog.HeartbeatInterval * 3;

    private const int MinDischargeDrop = 3;
    private const int MinChargeRise = 2;
    private const int EnoughDrop = 20;
    private static readonly TimeSpan MinActiveTime = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan MinChargeTime = TimeSpan.FromMinutes(4);
    private static readonly TimeSpan MaxPlausible = TimeSpan.FromDays(120);

    private readonly BatteryHealthLog _log;
    private readonly Func<DateTimeOffset> _clock;
    private readonly object _lock = new();
    private readonly Dictionary<string, List<BatterySample>> _samples;

    public BatteryHistory(BatteryHealthLog log, Func<DateTimeOffset>? clock = null)
    {
        _log = log;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _samples = log.Load(_clock() - Retention);
    }

    public void Record(Device device)
    {
        lock (_lock)
        {
            if (_log.Record(device) is not { } sample) return;
            if (!_samples.TryGetValue(device.Id, out var list)) _samples[device.Id] = list = new();
            list.Add(sample);
            var cutoff = sample.Time - Retention;
            if (list[0].Time < cutoff) list.RemoveAll(s => s.Time < cutoff);
        }
    }

    public IReadOnlyList<BatterySample> GetSamples(string deviceId, TimeSpan window)
    {
        var since = _clock() - window;
        lock (_lock)
        {
            return _samples.TryGetValue(deviceId, out var list)
                ? list.Where(s => s.Time >= since).ToArray()
                : [];
        }
    }

    /// <summary>
    /// Estimates the time left. The operating system's own figure wins when there is one;
    /// otherwise the rate comes from recorded use, ignoring time the device was away.
    /// Returns null until there is enough evidence for an honest number.
    /// </summary>
    public BatteryEstimate? Estimate(Device device)
    {
        if (!device.IsConnected || device.BatteryPct is not { } pct || device.ChargingState == ChargingState.Full)
            return null;

        var charging = device.ChargingState == ChargingState.Charging;
        if (device.TimeRemaining is { } reported && reported > TimeSpan.Zero && reported < MaxPlausible)
            return new BatteryEstimate(reported, charging);
        if (device.IsCoarseLevel) return null;

        lock (_lock)
        {
            if (!_samples.TryGetValue(device.Id, out var list) || list.Count == 0) return null;
            return charging ? EstimateToFull(list, pct) : EstimateToEmpty(list, pct);
        }
    }

    private BatteryEstimate? EstimateToFull(List<BatterySample> list, int pct)
    {
        if (pct >= 100) return null;

        // Only the current charge counts: every charger is different.
        var newest = list[^1];
        if (_clock() - newest.Time > MaxGap) return null;
        var first = newest;
        for (var i = list.Count - 2; i >= 0; i--)
        {
            var s = list[i];
            if (s.State != ChargingState.Charging || s.Pct > first.Pct || first.Time - s.Time > MaxGap) break;
            first = s;
        }

        var rise = newest.Pct - first.Pct;
        var elapsed = newest.Time - first.Time;
        if (newest.State != ChargingState.Charging || rise < MinChargeRise || elapsed < MinChargeTime) return null;
        return Plausible(elapsed * ((100.0 - pct) / rise), toFull: true);
    }

    private static BatteryEstimate? EstimateToEmpty(List<BatterySample> list, int pct)
    {
        if (pct <= 0) return null;

        // Walk back over recent use, summing drops only across intervals the device was in use.
        var drop = 0;
        var active = TimeSpan.Zero;
        for (var i = list.Count - 1; i > 0 && drop < EnoughDrop; i--)
        {
            var (older, newer) = (list[i - 1], list[i]);
            var span = newer.Time - older.Time;
            var onBattery = older.State is ChargingState.Discharging or ChargingState.Unknown &&
                            newer.State is ChargingState.Discharging or ChargingState.Unknown;
            // A rising level means it was charged, even when the source cannot say so.
            if (!onBattery || newer.Pct > older.Pct || span > MaxGap || span <= TimeSpan.Zero) continue;
            drop += older.Pct - newer.Pct;
            active += span;
        }

        if (drop < MinDischargeDrop || active < MinActiveTime) return null;
        return Plausible(active * ((double)pct / drop), toFull: false);
    }

    private static BatteryEstimate? Plausible(TimeSpan remaining, bool toFull)
        => remaining > TimeSpan.Zero && remaining < MaxPlausible ? new BatteryEstimate(remaining, toFull) : null;

    /// <summary>"about 3 h left", "about 25 min to full"; coarse on purpose, because the estimate is.</summary>
    public static string Format(BatteryEstimate e)
    {
        var t = e.Remaining;
        var text = t.TotalMinutes < 60 ? $"{Math.Max(5, (int)Math.Round(t.TotalMinutes / 5) * 5)} min"
            : t.TotalHours < 48 ? $"{(int)Math.Round(t.TotalHours)} h"
            : $"{(int)Math.Round(t.TotalDays)} days";
        return e.ToFull ? $"about {text} to full" : $"about {text} left";
    }
}
