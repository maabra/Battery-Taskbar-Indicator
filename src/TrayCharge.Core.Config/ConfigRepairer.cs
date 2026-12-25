using System.Text.RegularExpressions;

namespace TrayCharge.Core.Config;

public static partial class ConfigRepairer
{
    public const int MinPollMs = 5_000;
    public const int MaxPollMs = 600_000;
    public const string DefaultFont = "Inter";

    [GeneratedRegex("^#[0-9A-Fa-f]{6}([0-9A-Fa-f]{2})?$")]
    private static partial Regex HexColorRegex();

    /// <summary>The roundest built-in theme uses 8.</summary>
    public const int MaxCornerRadius = 12;

    public static List<string> Repair(
        AppConfig config,
        Func<string, bool>? fileExists = null,
        Func<string, bool>? fontExists = null,
        ISet<string>? knownDeviceIds = null)
    {
        fileExists ??= File.Exists;
        fontExists ??= _ => true;
        var repairs = new List<string>();

        // Ensure sections are non-null
        if (config.General is null) { config.General = new(); repairs.Add("Auto-repaired: missing general section restored."); }
        if (config.Devices is null) { config.Devices = new(); repairs.Add("Auto-repaired: missing devices section restored."); }
        if (config.Groups is null) { config.Groups = new(); repairs.Add("Auto-repaired: missing groups section restored."); }
        if (config.Appearance is null) { config.Appearance = new(); repairs.Add("Auto-repaired: missing appearance section restored."); }
        if (config.Alerts is null) { config.Alerts = new(); repairs.Add("Auto-repaired: missing alerts section restored."); }
        if (config.Appearance.StateColors is null) { config.Appearance.StateColors = new(); repairs.Add("Auto-repaired: missing stateColors restored."); }
        if (config.Appearance.Rules is null) { config.Appearance.Rules = new(); repairs.Add("Auto-repaired: missing dynamic rules restored."); }
        if (config.Alerts.QuietHours is null) { config.Alerts.QuietHours = new(); repairs.Add("Auto-repaired: missing quietHours restored."); }

        if (config.SchemaVersion < AppConfig.CurrentSchemaVersion)
        {
            config.SchemaVersion = AppConfig.CurrentSchemaVersion;
            repairs.Add($"Auto-repaired: updated schemaVersion to {AppConfig.CurrentSchemaVersion}.");
        }

        // General clamping
        var g = config.General;
        ClampInt(g.BasePollMs, MinPollMs, MaxPollMs, v => g.BasePollMs = v, "general.basePollMs", repairs);
        ClampInt(g.StaleGraceMinutes, 0, 1440, v => g.StaleGraceMinutes = v, "general.staleGraceMinutes", repairs);
        if (string.IsNullOrWhiteSpace(g.Language))
        {
            g.Language = "en";
            repairs.Add("Auto-repaired: empty language reverted to 'en'.");
        }

        // Appearance clamping & color checks
        var a = config.Appearance;
        ClampDouble(a.TintOpacity, 0.0, 1.0, v => a.TintOpacity = v, "appearance.tintOpacity", repairs);
        if (string.IsNullOrWhiteSpace(a.PresetName)) a.PresetName = ThemeLibrary.EditedName;
        ClampDouble(a.StateOpacity, 0.1, 1.0, v => a.StateOpacity = v, "appearance.stateOpacity", repairs);
        ClampInt(a.Padding, 0, 8, v => a.Padding = v, "appearance.padding", repairs);
        ClampInt(a.OffsetX, -8, 8, v => a.OffsetX = v, "appearance.offsetX", repairs);
        ClampInt(a.CornerRadius, 0, MaxCornerRadius, v => a.CornerRadius = v, "appearance.cornerRadius", repairs);
        ClampDouble(a.StrokeWidth, 0.0, 3.0, v => a.StrokeWidth = v, "appearance.strokeWidth", repairs);
        ClampDouble(a.GlowStrength, 0.0, 1.0, v => a.GlowStrength = v, "appearance.glowStrength", repairs);
        ClampInt(a.FontWeight, 100, 900, v => a.FontWeight = v, "appearance.fontWeight", repairs);
        ClampDouble(a.FontSize, 5.0, 24.0, v => a.FontSize = v, "appearance.fontSize", repairs);
        ClampDouble(a.FontOutlineWidth, 0.0, 3.0, v => a.FontOutlineWidth = v, "appearance.fontOutlineWidth", repairs);
        ClampDouble(a.Rules.MaximizedOpacity, 0.1, 1.0, v => a.Rules.MaximizedOpacity = v, "appearance.rules.maximizedOpacity", repairs);

        a.TintColor = FixColor(a.TintColor, "#12141A", "appearance.tintColor", repairs);
        var sc = a.StateColors;
        sc.Full = FixColor(sc.Full, "#3DDC84", "stateColors.full", repairs);
        sc.Normal = FixColor(sc.Normal, "#3DA5FF", "stateColors.normal", repairs);
        sc.Low = FixColor(sc.Low, "#FFB020", "stateColors.low", repairs);
        sc.Critical = FixColor(sc.Critical, "#FF4D4F", "stateColors.critical", repairs);
        sc.Charging = FixColor(sc.Charging, "#00E5FF", "stateColors.charging", repairs);
        sc.Disconnected = FixColor(sc.Disconnected, "#6B7280", "stateColors.disconnected", repairs);
        sc.Unknown = FixColor(sc.Unknown, "#9CA3AF", "stateColors.unknown", repairs);
        sc.RampRed = FixColor(sc.RampRed, "#F01D26", "stateColors.rampRed", repairs);
        sc.RampOrange = FixColor(sc.RampOrange, "#F67D20", "stateColors.rampOrange", repairs);
        sc.RampYellow = FixColor(sc.RampYellow, "#FAB043", "stateColors.rampYellow", repairs);
        sc.RampLime = FixColor(sc.RampLime, "#A9CF3C", "stateColors.rampLime", repairs);
        sc.RampGreen = FixColor(sc.RampGreen, "#3AB349", "stateColors.rampGreen", repairs);

        if (string.IsNullOrWhiteSpace(a.FontFamily) || !fontExists(a.FontFamily))
        {
            var old = string.IsNullOrWhiteSpace(a.FontFamily) ? "(empty)" : a.FontFamily;
            if (old != DefaultFont)
            {
                a.FontFamily = DefaultFont;
                repairs.Add($"Auto-repaired: missing font '{old}' reverted to '{DefaultFont}'.");
            }
            else
            {
                a.FontFamily = DefaultFont;
            }
        }

        // Alerts clamping & ordering (Warning > Critical > Emergency)
        var al = config.Alerts;
        ClampInt(al.Warning, 5, 80, v => al.Warning = v, "alerts.warning", repairs);
        ClampInt(al.Critical, 2, 70, v => al.Critical = v, "alerts.critical", repairs);
        ClampInt(al.Emergency, 1, 60, v => al.Emergency = v, "alerts.emergency", repairs);
        if (!(al.Warning > al.Critical && al.Critical > al.Emergency))
        {
            al.Warning = Math.Clamp(al.Warning, 3, 80);
            al.Critical = Math.Clamp(Math.Min(al.Critical, al.Warning - 1), 2, 79);
            al.Emergency = Math.Clamp(Math.Min(al.Emergency, al.Critical - 1), 1, 78);
            repairs.Add($"Auto-repaired: alert thresholds reordered to {al.Warning}% / {al.Critical}% / {al.Emergency}%.");
        }
        ClampInt(al.OverchargeReminderMinutes, 0, 1440, v => al.OverchargeReminderMinutes = v, "alerts.overchargeReminderMinutes", repairs);
        if (al.ChargedNotifyPct != 0)
            ClampInt(al.ChargedNotifyPct, 50, 100, v => al.ChargedNotifyPct = v, "alerts.chargedNotifyPct", repairs);
        ClampInt(al.DrainPctIn5Min, 5, 90, v => al.DrainPctIn5Min = v, "alerts.drainPctIn5Min", repairs);
        ClampInt(al.StuckReadingHours, 1, 72, v => al.StuckReadingHours = v, "alerts.stuckReadingHours", repairs);

        if (!TimeOnly.TryParse(al.QuietHours.Start, out _))
        {
            al.QuietHours.Start = "23:00";
            repairs.Add("Auto-repaired: invalid quietHours.start reverted to 23:00.");
        }
        if (!TimeOnly.TryParse(al.QuietHours.End, out _))
        {
            al.QuietHours.End = "07:00";
            repairs.Add("Auto-repaired: invalid quietHours.end reverted to 07:00.");
        }

        // Device icon checks & threshold clamping
        foreach (var id in config.Devices.Where(kv => kv.Value is null).Select(kv => kv.Key).ToList())
            config.Devices.Remove(id);
        foreach (var (id, ds) in config.Devices)
        {
            if (!string.IsNullOrWhiteSpace(ds.CustomIconPath) && !fileExists(ds.CustomIconPath))
            {
                var label = string.IsNullOrWhiteSpace(ds.Alias) ? id : ds.Alias;
                ds.CustomIconPath = null;
                repairs.Add($"Auto-repaired: missing icon for '{label}' reverted to default.");
            }
            if (ds.LowThreshold.HasValue)
            {
                var clamped = Math.Clamp(ds.LowThreshold.Value, 1, 80);
                if (clamped != ds.LowThreshold.Value)
                {
                    ds.LowThreshold = clamped;
                    repairs.Add($"Auto-repaired: clamped lowThreshold for '{id}' to {clamped}.");
                }
            }
        }

        // Groups: icons, duplicate IDs, orphaned IDs, empty groups
        var keptGroups = new List<TrayGroup>();
        foreach (var grp in config.Groups)
        {
            if (grp is null) continue;
            if (string.IsNullOrWhiteSpace(grp.Id))
            {
                grp.Id = Guid.NewGuid().ToString("N")[..8];
                repairs.Add($"Auto-repaired: assigned ID '{grp.Id}' to unnamed group.");
            }
            if (string.IsNullOrWhiteSpace(grp.Name))
            {
                grp.Name = "Group";
                repairs.Add($"Auto-repaired: empty group name set to 'Group'.");
            }
            if (!string.IsNullOrWhiteSpace(grp.CustomIconPath) && !fileExists(grp.CustomIconPath))
            {
                grp.CustomIconPath = null;
                repairs.Add($"Auto-repaired: missing icon for '{grp.Name}' reverted to default.");
            }

            grp.DeviceIds ??= new();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var cleanIds = new List<string>();
            foreach (var did in grp.DeviceIds)
            {
                if (string.IsNullOrWhiteSpace(did) || !seen.Add(did))
                {
                    repairs.Add($"Auto-repaired: removed duplicate/empty device ID from group '{grp.Name}'.");
                    continue;
                }
                if (knownDeviceIds is not null && !knownDeviceIds.Contains(did))
                {
                    repairs.Add($"Auto-repaired: removed orphaned device ID '{did}' from group '{grp.Name}'.");
                    continue;
                }
                cleanIds.Add(did);
            }
            grp.DeviceIds = cleanIds;

            if (grp.DeviceIds.Count == 0)
            {
                repairs.Add($"Auto-repaired: removed empty group '{grp.Name}'.");
                continue;
            }

            keptGroups.Add(grp);
        }
        config.Groups = keptGroups;

        return repairs;
    }

    public static bool IsValidHexColor(string? value)
        => !string.IsNullOrWhiteSpace(value) && HexColorRegex().IsMatch(value.Trim());

    private static string FixColor(string? value, string fallback, string name, List<string> repairs)
    {
        if (IsValidHexColor(value)) return value!.Trim();
        repairs.Add($"Auto-repaired: invalid color for {name} reverted to {fallback}.");
        return fallback;
    }

    private static void ClampInt(int value, int min, int max, Action<int> set, string name, List<string> repairs)
    {
        if (value < min || value > max)
        {
            var clamped = Math.Clamp(value, min, max);
            set(clamped);
            repairs.Add($"Auto-repaired: {name} clamped from {value} to {clamped}.");
        }
    }

    private static void ClampDouble(double value, double min, double max, Action<double> set, string name, List<string> repairs)
    {
        if (double.IsNaN(value) || double.IsInfinity(value) || value < min || value > max)
        {
            var clamped = double.IsNaN(value) || double.IsInfinity(value) ? min : Math.Clamp(value, min, max);
            set(clamped);
            repairs.Add($"Auto-repaired: {name} clamped from {value} to {clamped:0.##}.");
        }
    }
}
