using System.Text.Json.Serialization;

namespace TrayCharge.Core.Config;

public sealed class AppConfig
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public GeneralConfig General { get; set; } = new();
    public Dictionary<string, DeviceSettings> Devices { get; set; } = new();
    public List<TrayGroup> Groups { get; set; } = new();
    public AppearanceConfig Appearance { get; set; } = new();
    public AlertsConfig Alerts { get; set; } = new();
}

public sealed class GeneralConfig
{
    public bool StartWithOS { get; set; }
    public bool StartMinimized { get; set; }
    public bool DemoDevices { get; set; }
    public int BasePollMs { get; set; } = 30_000;
    public int StaleGraceMinutes { get; set; } = 30;
    public string Language { get; set; } = "en";
}

public sealed class DeviceSettings
{
    public string? Alias { get; set; }
    public bool Hidden { get; set; }
    public string? CustomIconPath { get; set; }
    public string? CategoryOverride { get; set; }
    public int? LowThreshold { get; set; }
    /// <summary>When true this device never raises alerts (low, charged, drain, stuck reading).</summary>
    public bool MuteAlerts { get; set; }

    /// <summary>True when nothing is set, so there is no need to store the entry.</summary>
    [JsonIgnore]
    public bool IsDefault => string.IsNullOrWhiteSpace(Alias) && !Hidden && CustomIconPath is null &&
                             CategoryOverride is null && LowThreshold is null && !MuteAlerts;
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GroupLayout
{
    Single,
    SideBySide,
    Stacked,
    Grid2x2,
    Carousel
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum IconStyle
{
    SolidBar,
    Vertical,
    Horizontal,
    Ring,
    Numeric,
    SilhouetteBar,
    /// <summary>Blocky filled rounded-rect tile with the percentage inside.</summary>
    Badge,
    /// <summary>Device silhouette above the percentage, both tinted by state ("one icon per device").</summary>
    SilhouetteNumeric,
    /// <summary>Ring/arc gauge around the device silhouette ("Dark taskbar" ring style).</summary>
    SilhouetteRing,
    /// <summary>Monochrome line-art glyph with the percentage beside it (taskbar-hub reference screenshot).</summary>
    TaskbarMinimal,
    /// <summary>Windows 11 system tray battery: bold rounded outline, level-tinted fill, bolt overlay when charging ("New Battery icons" reference).</summary>
    Win11
}

public sealed class TrayGroup
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "Group";
    public List<string> DeviceIds { get; set; } = new();
    public GroupLayout Layout { get; set; } = GroupLayout.Single;
    public IconStyle Style { get; set; } = IconStyle.SolidBar;
    public string? CustomIconPath { get; set; }
    public bool ShowPercent { get; set; } = true;

    /// <summary>
    /// Renders device-shaped variants of the group's style: the battery container is replaced
    /// by a recognizable glyph (mouse, keyboard, gamepad, headset, earbud, case, stylus, laptop)
    /// combined with the style's fill treatment (bar, ring, numeric). No effect on Badge/Badge tiles
    /// or Win11, which keep their number/battery treatment.
    /// </summary>
    public bool UseDeviceIcon { get; set; }
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum WindowMaterial
{
    Mica,
    MicaAlt,
    Acrylic,
    Blur,
    Clear,
    Opaque
}

public sealed class AppearanceConfig
{
    public WindowMaterial Material { get; set; } = WindowMaterial.Mica;
    public string TintColor { get; set; } = "#12141A";
    public double TintOpacity { get; set; } = 0.85;
    public int Padding { get; set; } = 1;
    public int OffsetX { get; set; } = 0;
    public int CornerRadius { get; set; } = 2;
    public double StrokeWidth { get; set; } = 1.0;
    public double GlowStrength { get; set; } = 0.0;
    public string FontFamily { get; set; } = "Inter";
    public int FontWeight { get; set; } = 700;
    public double FontSize { get; set; } = 9.0;
    public double FontOutlineWidth { get; set; } = 1.0;
    public bool PixelSnap { get; set; } = true;
    public StateColorsConfig StateColors { get; set; } = new();
    public double StateOpacity { get; set; } = 1.0;
    public bool AnimateCharging { get; set; } = true;
    /// <summary>Style used for auto-generated groups (one icon per device) when the user has not saved explicit groups.</summary>
    public IconStyle DefaultStyle { get; set; } = IconStyle.SolidBar;
    /// <summary>Percentage visibility for auto-generated icons (explicit groups carry their own setting).</summary>
    public bool DefaultShowPercent { get; set; } = true;
    /// <summary>Device-shaped glyphs for auto-generated icons (explicit groups carry their own setting).</summary>
    public bool DefaultUseDeviceIcon { get; set; }
    /// <summary>With user-defined groups: also show an automatic icon for each device that is in none of them.</summary>
    public bool ShowUngroupedDevices { get; set; }
    public string PresetName { get; set; } = "Blocky Industrial";
    /// <summary>Id of the active theme (built-in or custom). Null when the user hand-edited settings ("Custom").</summary>
    public string? ThemeId { get; set; } = ThemeLibrary.DefaultThemeId;
    public DynamicRulesConfig Rules { get; set; } = new();
}

public sealed class StateColorsConfig
{
    public string Full { get; set; } = "#3DDC84";
    public string Normal { get; set; } = "#3DA5FF";
    public string Low { get; set; } = "#FFB020";
    public string Critical { get; set; } = "#FF4D4F";
    public string Charging { get; set; } = "#00E5FF";
    public string Disconnected { get; set; } = "#6B7280";
    public string Unknown { get; set; } = "#9CA3AF";

    /// <summary>When true, discharging devices are tinted by a continuous red→orange→yellow→lime→green level ramp instead of the banded state colors.</summary>
    public bool UseLevelRamp { get; set; }
    public string RampRed { get; set; } = "#F01D26";
    public string RampOrange { get; set; } = "#F67D20";
    public string RampYellow { get; set; } = "#FAB043";
    public string RampLime { get; set; } = "#A9CF3C";
    public string RampGreen { get; set; } = "#3AB349";
}

public sealed class DynamicRulesConfig
{
    public bool FollowOsTheme { get; set; } = true;
    public bool HideIconsInFullscreen { get; set; }
    public bool DimInFullscreen { get; set; } = true;
    public double MaximizedOpacity { get; set; } = 0.95;
    public bool BatterySaverMinimal { get; set; } = true;
}

public sealed class AlertsConfig
{
    public int Warning { get; set; } = 20;
    public int Critical { get; set; } = 10;
    public int Emergency { get; set; } = 5;
    public bool Sound { get; set; } = true;
    public QuietHoursConfig QuietHours { get; set; } = new();
    public bool SuppressInFullscreen { get; set; } = true;
    /// <summary>Notify once when a charging device reaches this level; 0 disables the notification.</summary>
    public int ChargedNotifyPct { get; set; }
    public int OverchargeReminderMinutes { get; set; } = 120;
    public int DrainPctIn5Min { get; set; } = 20;
    public int StuckReadingHours { get; set; } = 12;
}

public sealed class QuietHoursConfig
{
    public bool Enabled { get; set; }
    public string Start { get; set; } = "23:00";
    public string End { get; set; } = "07:00";
}
