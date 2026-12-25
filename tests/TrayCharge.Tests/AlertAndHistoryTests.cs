using TrayCharge.Core.Config;
using TrayCharge.Core.Devices;
using TrayCharge.Core.Safety;

namespace TrayCharge.Tests;

public sealed class AlertAndHistoryTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("TrayChargeHistory_").FullName;
    private DateTimeOffset _now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static Device Dev(int pct, ChargingState state = ChargingState.Discharging, string name = "Mouse", bool coarse = false)
        => new() { Id = "d1", Name = name, BatteryPct = pct, ChargingState = state, IsConnected = true, IsCoarseLevel = coarse };

    private static readonly AlertContext Normal = new(false, false);

    // ---------- alerts ----------

    [Fact]
    public void RisingBattery_NeverRaisesAMilderAlert()
    {
        var engine = new AlertEngine(() => _now);
        var cfg = new AlertsConfig { Warning = 20, Critical = 10, Emergency = 5 };
        Assert.Equal(AlertLevel.Emergency, Assert.Single(engine.Evaluate(Dev(4), cfg, Normal)).Level);
        // A source that cannot report charging: the level climbs while "discharging".
        for (var pct = 5; pct <= 30; pct++) Assert.Empty(engine.Evaluate(Dev(pct), cfg, Normal));
        // Re-armed after recovering.
        Assert.Equal(AlertLevel.Warning, Assert.Single(engine.Evaluate(Dev(20), cfg, Normal)).Level);
    }

    [Fact]
    public void AlertHeldBackByFullscreen_IsDeliveredAfterwards_Once()
    {
        var engine = new AlertEngine(() => _now);
        var cfg = new AlertsConfig { Warning = 20, SuppressInFullscreen = true };
        Assert.Equal(AlertDelivery.Subtle, Assert.Single(engine.Evaluate(Dev(18), cfg, new(true, false))).Delivery);
        Assert.Empty(engine.Evaluate(Dev(18), cfg, new(true, false)));
        Assert.Equal(AlertDelivery.Normal, Assert.Single(engine.Evaluate(Dev(18), cfg, Normal)).Delivery);
        Assert.Empty(engine.Evaluate(Dev(18), cfg, Normal));
    }

    [Fact]
    public void ChargedNotification_NeedsToHaveSeenTheChargeStart()
    {
        var cfg = new AlertsConfig { ChargedNotifyPct = 80 };
        var engine = new AlertEngine(() => _now);
        Assert.Empty(engine.Evaluate(Dev(90, ChargingState.Charging), cfg, Normal));

        engine = new AlertEngine(() => _now);
        Assert.Empty(engine.Evaluate(Dev(79, ChargingState.Charging), cfg, Normal));
        Assert.Equal(AlertLevel.Charged, Assert.Single(engine.Evaluate(Dev(80, ChargingState.Charging), cfg, Normal)).Level);
        Assert.Empty(engine.Evaluate(Dev(81, ChargingState.Charging), cfg, Normal));
    }

    [Fact]
    public void CoarseLevels_DoNotLookLikeAbnormalDrain()
    {
        var engine = new AlertEngine(() => _now);
        engine.Evaluate(Dev(65, coarse: true), new(), Normal);
        _now = _now.AddMinutes(1);
        Assert.Empty(engine.Evaluate(Dev(30, coarse: true), new(), Normal));
    }

    // ---------- safe mode ----------

    [Fact]
    public void SafeModeRestore_KeepsOriginalsAndUserEdits()
    {
        var original = new AppConfig();
        original.Appearance.Material = WindowMaterial.Opaque + 1;
        original.Appearance.GlowStrength = 0.4;
        original.General.BasePollMs = 30_000;
        original.Devices["d1"] = new DeviceSettings { CustomIconPath = "/icons/a.png" };

        var running = SafeModePolicy.Apply(original);
        Assert.Null(running.Devices["d1"].CustomIconPath);
        running.General.BasePollMs = 45_000; // edited by the user during safe mode

        var saved = SafeModePolicy.Restore(running, original);
        Assert.Equal(original.Appearance.Material, saved.Appearance.Material);
        Assert.Equal(0.4, saved.Appearance.GlowStrength);
        Assert.Equal("/icons/a.png", saved.Devices["d1"].CustomIconPath);
        Assert.Equal(45_000, saved.General.BasePollMs);
    }

    // ---------- history ----------

    [Fact]
    public void Log_StoresChangesAndHeartbeatsOnly_AndReloads()
    {
        var log = new BatteryHealthLog(_dir, () => _now);
        Assert.NotNull(log.Record(Dev(50, name: "=cmd,\"evil\"")));
        _now = _now.AddMinutes(1);
        Assert.Null(log.Record(Dev(50)));
        Assert.NotNull(log.Record(Dev(49)));
        _now += BatteryHealthLog.HeartbeatInterval;
        Assert.NotNull(log.Record(Dev(49)));

        var lines = File.ReadAllLines(log.FilePath);
        Assert.Equal(4, lines.Length);
        Assert.All(lines, l => Assert.Equal(7, l.Split(',').Length));
        Assert.Contains(",'=cmd", lines[1]);

        var loaded = new BatteryHealthLog(_dir, () => _now).Load(_now.AddDays(-1));
        Assert.Equal([50, 49, 49], loaded["d1"].Select(s => s.Pct));
    }

    [Fact]
    public void Estimate_UsesActiveTimeOnly()
    {
        var history = new BatteryHistory(new BatteryHealthLog(_dir, () => _now), () => _now);
        history.Record(Dev(80));
        Assert.Null(history.Estimate(Dev(80)));

        for (var pct = 79; pct >= 70; pct--) // 1 % every 6 minutes
        {
            _now = _now.AddMinutes(6);
            history.Record(Dev(pct));
            if (pct == 75) _now = _now.AddHours(9); // switched off overnight
        }

        var estimate = history.Estimate(Dev(70))!.Value;
        Assert.False(estimate.ToFull);
        Assert.InRange(estimate.Remaining.TotalHours, 6.9, 7.1); // 70 % at 10 %/h
        Assert.Equal("about 7 h left", BatteryHistory.Format(estimate));
    }

    [Fact]
    public void Estimate_ToFull_UsesTheCurrentCharge()
    {
        var history = new BatteryHistory(new BatteryHealthLog(_dir, () => _now), () => _now);
        history.Record(Dev(20));
        for (var pct = 20; pct <= 40; pct += 2)
        {
            _now = _now.AddMinutes(2);
            history.Record(Dev(pct, ChargingState.Charging));
        }
        var estimate = history.Estimate(Dev(40, ChargingState.Charging))!.Value;
        Assert.True(estimate.ToFull);
        Assert.InRange(estimate.Remaining.TotalMinutes, 59, 61);
        Assert.Null(history.Estimate(Dev(100, ChargingState.Full)));
    }

    [Fact]
    public void Estimate_PrefersTheOperatingSystem_AndRefusesCoarseLevels()
    {
        var history = new BatteryHistory(new BatteryHealthLog(_dir, () => _now), () => _now);
        Assert.Equal(TimeSpan.FromHours(2), history.Estimate(Dev(50) with { TimeRemaining = TimeSpan.FromHours(2) })!.Value.Remaining);
        Assert.Null(history.Estimate(Dev(50, coarse: true)));
    }
}
