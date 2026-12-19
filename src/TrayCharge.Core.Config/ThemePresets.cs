namespace TrayCharge.Core.Config;

/// <summary>
/// Named appearance presets. Each one configures the window material/tint AND suggests
/// an icon style + layout so a single click gives a complete, non-bland look.
/// Presets are modelled on the reference screenshots (Win11 tray battery, dark ring gauge,
/// per-device colored silhouettes, classic ramp battery, monochrome line glyph, blocky badge).
/// </summary>
public static class ThemePresets
{
    public static readonly IReadOnlyList<string> Names =
    [
        "Win11 Classic",
        "Win11 Badge",
        "Dark Ring",
        "Per-Device Color",
        "Classic Ramp",
        "Line Minimal",
        "Blocky Badge",
        "Cyber Neon",
        "High Contrast",
        "Blocky Industrial"
    ];

    /// <summary>Applies the preset to the whole app config (appearance + every tray group).</summary>
    public static void Apply(AppConfig cfg, string presetName)
    {
        var a = cfg.Appearance;
        a.PresetName = presetName;

        switch (presetName)
        {
            case "Win11 Classic":
                a.Material = WindowMaterial.Opaque;
                a.TintColor = "#202020";
                a.TintOpacity = 0.96;
                a.CornerRadius = 4;
                a.StrokeWidth = 1.25;
                a.GlowStrength = 0.0;
                a.StateColors = new StateColorsConfig
                {
                    Full = "#4CC26B",
                    Normal = "#4CC26B",
                    Low = "#FFB900",
                    Critical = "#FF4343",
                    Charging = "#4CC26B",
                    Disconnected = "#8A8A8A",
                    Unknown = "#8A8A8A"
                };
                ApplyToGroups(cfg, IconStyle.Win11, showPercent: false);
                return;

            case "Win11 Badge":
                a.Material = WindowMaterial.Mica;
                a.TintColor = "#17141F";
                a.TintOpacity = 0.90;
                a.CornerRadius = 6;
                a.StrokeWidth = 0.0;
                a.GlowStrength = 0.10;
                a.StateColors = new StateColorsConfig
                {
                    Full = "#7C5CFC",
                    Normal = "#7C5CFC",
                    Low = "#F5A623",
                    Critical = "#E2231A",
                    Charging = "#7C5CFC",
                    Disconnected = "#52525E",
                    Unknown = "#6E6E7A"
                };
                ApplyToGroups(cfg, IconStyle.Badge, showPercent: true);
                return;

            case "Dark Ring":
                a.Material = WindowMaterial.Mica;
                a.TintColor = "#10131A";
                a.TintOpacity = 0.88;
                a.CornerRadius = 8;
                a.StrokeWidth = 1.0;
                a.GlowStrength = 0.05;
                a.StateColors = new StateColorsConfig
                {
                    Full = "#FFFFFF",
                    Normal = "#FFFFFF",
                    Low = "#F5A623",
                    Critical = "#E2231A",
                    Charging = "#22C55E",
                    Disconnected = "#6B7280",
                    Unknown = "#9CA3AF"
                };
                ApplyToGroups(cfg, IconStyle.SilhouetteRing, showPercent: true);
                return;

            case "Per-Device Color":
                a.Material = WindowMaterial.Mica;
                a.TintColor = "#0B0E14";
                a.TintOpacity = 0.90;
                a.CornerRadius = 2;
                a.StrokeWidth = 1.0;
                a.GlowStrength = 0.0;
                a.StateColors = RampColors();
                a.StateColors.UseLevelRamp = true;
                ApplyToGroups(cfg, IconStyle.SilhouetteNumeric, showPercent: true);
                return;

            case "Classic Ramp":
                a.Material = WindowMaterial.Mica;
                a.TintColor = "#12141A";
                a.TintOpacity = 0.85;
                a.CornerRadius = 2;
                a.StrokeWidth = 1.0;
                a.GlowStrength = 0.0;
                a.StateColors = RampColors();
                a.StateColors.UseLevelRamp = true;
                ApplyToGroups(cfg, IconStyle.SolidBar, showPercent: true);
                return;

            case "Line Minimal":
                a.Material = WindowMaterial.Mica;
                a.TintColor = "#141414";
                a.TintOpacity = 0.90;
                a.CornerRadius = 0;
                a.StrokeWidth = 0.0;
                a.GlowStrength = 0.0;
                a.PixelSnap = true;
                a.StateColors = new StateColorsConfig
                {
                    Full = "#FFFFFF",
                    Normal = "#D4D4D4",
                    Low = "#A3A3A3",
                    Critical = "#737373",
                    Charging = "#F5F5F5",
                    Disconnected = "#525252",
                    Unknown = "#737373"
                };
                ApplyToGroups(cfg, IconStyle.TaskbarMinimal, showPercent: true);
                return;

            case "Blocky Badge":
                a.Material = WindowMaterial.Opaque;
                a.TintColor = "#0A0B0E";
                a.TintOpacity = 0.94;
                a.CornerRadius = 2;
                a.StrokeWidth = 0.0;
                a.GlowStrength = 0.0;
                a.StateColors = new StateColorsConfig
                {
                    Full = "#101114",
                    Normal = "#101114",
                    Low = "#101114",
                    Critical = "#C42B1C",
                    Charging = "#101114",
                    Disconnected = "#101114",
                    Unknown = "#2A2C31"
                };
                ApplyToGroups(cfg, IconStyle.Badge, showPercent: true);
                return;

            case "Cyber Neon":
                a.Material = WindowMaterial.Acrylic;
                a.TintColor = "#0B0E17";
                a.TintOpacity = 0.80;
                a.CornerRadius = 1;
                a.StrokeWidth = 1.0;
                a.GlowStrength = 0.6;
                a.StateColors = new StateColorsConfig
                {
                    Full = "#00F5A0",
                    Normal = "#00D9F5",
                    Low = "#FFE600",
                    Critical = "#FF2A6D",
                    Charging = "#B517FF",
                    Disconnected = "#4A5568",
                    Unknown = "#718096"
                };
                ApplyToGroups(cfg, IconStyle.Ring, showPercent: true);
                return;

            case "High Contrast":
                a.Material = WindowMaterial.Opaque;
                a.TintColor = "#000000";
                a.TintOpacity = 1.0;
                a.CornerRadius = 0;
                a.StrokeWidth = 1.5;
                a.GlowStrength = 0.0;
                a.StateColors = new StateColorsConfig
                {
                    Full = "#00FF00",
                    Normal = "#00FFFF",
                    Low = "#FFFF00",
                    Critical = "#FF0000",
                    Charging = "#FFFFFF",
                    Disconnected = "#808080",
                    Unknown = "#C0C0C0"
                };
                ApplyToGroups(cfg, IconStyle.Win11, showPercent: true);
                return;

            default: // Blocky Industrial
                a.Material = WindowMaterial.Mica;
                a.TintColor = "#12141A";
                a.TintOpacity = 0.85;
                a.CornerRadius = 2;
                a.StrokeWidth = 1.0;
                a.GlowStrength = 0.0;
                a.StateColors = new StateColorsConfig();
                ApplyToGroups(cfg, IconStyle.SolidBar, showPercent: true);
                return;
        }
    }

    /// <summary>Appearance-only overload (kept for callers that do not own the group list).</summary>
    public static void Apply(AppearanceConfig a, string presetName)
    {
        Apply(new AppConfig { Appearance = a }, presetName);
    }

    private static StateColorsConfig RampColors() => new()
    {
        RampRed = "#F01D26",
        RampOrange = "#F67D20",
        RampYellow = "#FAB043",
        RampLime = "#A9CF3C",
        RampGreen = "#3AB349"
    };

    private static void ApplyToGroups(AppConfig cfg, IconStyle style, bool showPercent)
    {
        cfg.Appearance.DefaultStyle = style;
        foreach (var g in cfg.Groups)
        {
            g.Style = style;
            g.ShowPercent = showPercent;
        }
    }
}
