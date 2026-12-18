using TrayCharge.Core.Config;
using TrayCharge.Core.Devices;

namespace TrayCharge.Core.Safety;

public enum AlertLevel
{
    Warning,
    Critical,
    Emergency,
    Overcharge,
    AbnormalDrain,
    StuckReading
}

public enum AlertDelivery
{
    Normal,
    Subtle
}

public sealed record Alert(
    string DeviceId,
    string DeviceName,
    AlertLevel Level,
    AlertDelivery Delivery,
    string Message,
    DateTimeOffset Timestamp);

public sealed record AlertContext(bool IsFullscreen, bool IsMuted);

public sealed class AlertEngine
{
    public const int HysteresisPct = 3;

    private readonly Func<DateTimeOffset> _clock;
    private readonly Dictionary<string, DeviceAlertState> _states = new(StringComparer.Ordinal);

    public AlertEngine(Func<DateTimeOffset>? clock = null)
    {
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public IReadOnlyList<Alert> Evaluate(Device device, AlertsConfig cfg, AlertContext context, int? deviceLowThreshold = null)
    {
        var alerts = new List<Alert>();
        if (!device.IsConnected || !device.BatteryPct.HasValue) return alerts;

        var now = _clock();
        var pct = device.BatteryPct.Value;
        var delivery = ShouldDeliverSubtle(cfg, context, now) ? AlertDelivery.Subtle : AlertDelivery.Normal;

        if (!_states.TryGetValue(device.Id, out var st))
        {
            st = new DeviceAlertState();
            _states[device.Id] = st;
        }

        // Low-battery stage transitions with hysteresis
        var warning = deviceLowThreshold ?? cfg.Warning;
        var critical = Math.Min(cfg.Critical, warning - 1);
        var emergency = Math.Min(cfg.Emergency, critical - 1);

        if (device.ChargingState == ChargingState.Charging || device.ChargingState == ChargingState.Full)
        {
            st.FiredStage = null;
        }
        else
        {
            // Re-arm when battery rises above threshold + hysteresis
            if (st.FiredStage == AlertLevel.Warning && pct > warning + HysteresisPct) st.FiredStage = null;
            if (st.FiredStage == AlertLevel.Critical && pct > critical + HysteresisPct) st.FiredStage = null;
            if (st.FiredStage == AlertLevel.Emergency && pct > emergency + HysteresisPct) st.FiredStage = null;

            if (pct <= emergency && st.FiredStage != AlertLevel.Emergency)
            {
                st.FiredStage = AlertLevel.Emergency;
                alerts.Add(new Alert(device.Id, device.DisplayName, AlertLevel.Emergency, delivery,
                    $"{device.DisplayName} is at {pct}% (Emergency).", now));
            }
            else if (pct <= critical && st.FiredStage is null or AlertLevel.Warning)
            {
                st.FiredStage = AlertLevel.Critical;
                alerts.Add(new Alert(device.Id, device.DisplayName, AlertLevel.Critical, delivery,
                    $"{device.DisplayName} is at {pct}% (Critical).", now));
            }
            else if (pct <= warning && st.FiredStage is null)
            {
                st.FiredStage = AlertLevel.Warning;
                alerts.Add(new Alert(device.Id, device.DisplayName, AlertLevel.Warning, delivery,
                    $"{device.DisplayName} is low ({pct}%).", now));
            }
        }

        // Overcharge reminder
        if (cfg.OverchargeReminderMinutes > 0 && pct >= 100 &&
            device.ChargingState is ChargingState.Charging or ChargingState.Full)
        {
            st.FullChargedSince ??= now;
            if (!st.OverchargeFired && (now - st.FullChargedSince.Value).TotalMinutes >= cfg.OverchargeReminderMinutes)
            {
                st.OverchargeFired = true;
                alerts.Add(new Alert(device.Id, device.DisplayName, AlertLevel.Overcharge, delivery,
                    $"{device.DisplayName} has been at 100% plugged in for {cfg.OverchargeReminderMinutes}m. Consider unplugging to preserve battery health.", now));
            }
        }
        else
        {
            st.FullChargedSince = null;
            st.OverchargeFired = false;
        }

        // Abnormal drain detection (>= DrainPctIn5Min drop within 5 minutes)
        st.Samples.Add((now, pct));
        var windowStart = now.AddMinutes(-5);
        st.Samples.RemoveAll(s => s.Time < windowStart);
        if (st.Samples.Count >= 2 && device.ChargingState != ChargingState.Charging)
        {
            var maxRecent = st.Samples.Max(s => s.Pct);
            var drop = maxRecent - pct;
            if (drop >= cfg.DrainPctIn5Min && (!st.LastDrainAlert.HasValue || (now - st.LastDrainAlert.Value).TotalMinutes >= 10))
            {
                st.LastDrainAlert = now;
                alerts.Add(new Alert(device.Id, device.DisplayName, AlertLevel.AbnormalDrain, delivery,
                    $"{device.DisplayName} dropped {drop}% within 5 minutes (possible battery degradation).", now));
            }
        }

        // Stuck reading detection (same % while discharging for N hours)
        if (device.ChargingState == ChargingState.Discharging)
        {
            if (st.StuckPct == pct)
            {
                st.StuckSince ??= now;
                if (!st.StuckFired && (now - st.StuckSince.Value).TotalHours >= cfg.StuckReadingHours)
                {
                    st.StuckFired = true;
                    alerts.Add(new Alert(device.Id, device.DisplayName, AlertLevel.StuckReading, delivery,
                        $"{device.DisplayName} battery reading has stayed at {pct}% for {cfg.StuckReadingHours}h while discharging.", now));
                }
            }
            else
            {
                st.StuckPct = pct;
                st.StuckSince = now;
                st.StuckFired = false;
            }
        }
        else
        {
            st.StuckPct = null;
            st.StuckSince = null;
            st.StuckFired = false;
        }

        return alerts;
    }

    public static bool IsWithinQuietHours(QuietHoursConfig qh, DateTimeOffset now)
    {
        if (!qh.Enabled) return false;
        if (!TimeOnly.TryParse(qh.Start, out var start) || !TimeOnly.TryParse(qh.End, out var end))
            return false;

        var current = TimeOnly.FromDateTime(now.LocalDateTime);
        if (start <= end)
            return current >= start && current < end;

        // Wraps across midnight (e.g., 23:00 -> 07:00)
        return current >= start || current < end;
    }

    private static bool ShouldDeliverSubtle(AlertsConfig cfg, AlertContext context, DateTimeOffset now)
        => context.IsMuted ||
           (cfg.SuppressInFullscreen && context.IsFullscreen) ||
           IsWithinQuietHours(cfg.QuietHours, now);

    private sealed class DeviceAlertState
    {
        public AlertLevel? FiredStage { get; set; }
        public DateTimeOffset? FullChargedSince { get; set; }
        public bool OverchargeFired { get; set; }
        public List<(DateTimeOffset Time, int Pct)> Samples { get; } = new();
        public DateTimeOffset? LastDrainAlert { get; set; }
        public int? StuckPct { get; set; }
        public DateTimeOffset? StuckSince { get; set; }
        public bool StuckFired { get; set; }
    }
}
