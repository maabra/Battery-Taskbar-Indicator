using TrayCharge.Core.Config;
using TrayCharge.Core.Devices;
using TrayCharge.Core.Safety;

namespace TrayCharge.Tests;

public sealed class SafetyTests : IDisposable
{
    private readonly string _dir;

    public SafetyTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "TrayChargeSafety_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void CrashGuard_ThreeStartsIn60s_EntersSafeMode_AndRecoverClears()
    {
        var now = DateTimeOffset.UtcNow;
        var path = Path.Combine(_dir, "crash.json");
        var guard = new CrashGuard(path, () => now);

        Assert.False(guard.RecordStart());
        now = now.AddSeconds(10);
        Assert.False(guard.RecordStart());
        now = now.AddSeconds(10);
        Assert.True(guard.RecordStart());
        Assert.True(guard.IsSafeMode);

        guard.Recover();
        Assert.False(guard.IsSafeMode);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void CrashGuard_SpreadStarts_DoNotEnterSafeMode()
    {
        var now = DateTimeOffset.UtcNow;
        var path = Path.Combine(_dir, "crash2.json");
        var guard = new CrashGuard(path, () => now);

        Assert.False(guard.RecordStart());
        now = now.AddSeconds(45);
        Assert.False(guard.RecordStart());
        now = now.AddSeconds(45);
        Assert.False(guard.RecordStart());
    }

    [Fact]
    public void AlertEngine_StageTransitionsAndHysteresis()
    {
        var now = DateTimeOffset.UtcNow;
        var engine = new AlertEngine(() => now);
        var cfg = new AlertsConfig { Warning = 20, Critical = 10, Emergency = 5 };
        var ctx = new AlertContext(IsFullscreen: false, IsMuted: false);

        Device Dev(int pct, ChargingState st = ChargingState.Discharging) => new()
        {
            Id = "d1", Name = "Pad", BatteryPct = pct, ChargingState = st, IsConnected = true
        };

        var a1 = engine.Evaluate(Dev(20), cfg, ctx);
        Assert.Contains(a1, x => x.Level == AlertLevel.Warning);

        // Within hysteresis -> should NOT fire warning again
        var a2 = engine.Evaluate(Dev(21), cfg, ctx);
        Assert.Empty(a2);

        // Escalate to critical
        var a3 = engine.Evaluate(Dev(10), cfg, ctx);
        Assert.Contains(a3, x => x.Level == AlertLevel.Critical);

        // Escalate to emergency
        var a4 = engine.Evaluate(Dev(4), cfg, ctx);
        Assert.Contains(a4, x => x.Level == AlertLevel.Emergency);

        // Charge re-arms
        engine.Evaluate(Dev(50, ChargingState.Charging), cfg, ctx);
        var a5 = engine.Evaluate(Dev(19), cfg, ctx);
        Assert.Contains(a5, x => x.Level == AlertLevel.Warning);
    }

    [Fact]
    public void AlertEngine_QuietHoursAcrossMidnight_ReturnsTrue()
    {
        var qh = new QuietHoursConfig { Enabled = true, Start = "23:00", End = "07:00" };
        var offset = TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 1, 1, 12, 0, 0));
        var late = new DateTimeOffset(2026, 1, 1, 23, 30, 0, offset);
        var early = new DateTimeOffset(2026, 1, 2, 6, 15, 0, offset);
        var noon = new DateTimeOffset(2026, 1, 2, 12, 0, 0, offset);

        Assert.True(AlertEngine.IsWithinQuietHours(qh, late));
        Assert.True(AlertEngine.IsWithinQuietHours(qh, early));
        Assert.False(AlertEngine.IsWithinQuietHours(qh, noon));
    }

    [Fact]
    public void AlertEngine_Overcharge_AbnormalDrain_AndStuckReading()
    {
        var now = DateTimeOffset.UtcNow;
        var engine = new AlertEngine(() => now);
        var cfg = new AlertsConfig { OverchargeReminderMinutes = 60, DrainPctIn5Min = 20, StuckReadingHours = 4 };
        var ctx = new AlertContext(false, false);

        Device Dev(string id, int pct, ChargingState st) => new()
        {
            Id = id, Name = id, BatteryPct = pct, ChargingState = st, IsConnected = true
        };

        // Overcharge
        Assert.Empty(engine.Evaluate(Dev("oc", 100, ChargingState.Charging), cfg, ctx));
        now = now.AddMinutes(61);
        Assert.Contains(engine.Evaluate(Dev("oc", 100, ChargingState.Full), cfg, ctx), a => a.Level == AlertLevel.Overcharge);

        // Abnormal drain: 80% -> 55% in 4 min
        Assert.Empty(engine.Evaluate(Dev("dr", 80, ChargingState.Discharging), cfg, ctx));
        now = now.AddMinutes(4);
        Assert.Contains(engine.Evaluate(Dev("dr", 55, ChargingState.Discharging), cfg, ctx), a => a.Level == AlertLevel.AbnormalDrain);

        // Stuck reading: 70% for 5h
        Assert.Empty(engine.Evaluate(Dev("st", 70, ChargingState.Discharging), cfg, ctx));
        now = now.AddHours(5);
        Assert.Contains(engine.Evaluate(Dev("st", 70, ChargingState.Discharging), cfg, ctx), a => a.Level == AlertLevel.StuckReading);
    }
}
