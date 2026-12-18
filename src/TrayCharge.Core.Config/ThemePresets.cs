namespace TrayCharge.Core.Config;

public static class ThemePresets
{
    public static readonly IReadOnlyList<string> Names =
    [
        "Blocky Industrial",
        "Cyber Neon",
        "Monochrome Minimal",
        "Translucent Glass",
        "High Contrast"
    ];

    public static void Apply(AppearanceConfig a, string presetName)
    {
        switch (presetName)
        {
            case "Cyber Neon":
                a.PresetName = presetName;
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
                break;

            case "Monochrome Minimal":
                a.PresetName = presetName;
                a.Material = WindowMaterial.Mica;
                a.TintColor = "#141414";
                a.TintOpacity = 0.90;
                a.CornerRadius = 0;
                a.StrokeWidth = 0.0;
                a.GlowStrength = 0.0;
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
                break;

            case "Translucent Glass":
                a.PresetName = presetName;
                a.Material = WindowMaterial.Blur;
                a.TintColor = "#1E293B";
                a.TintOpacity = 0.45;
                a.CornerRadius = 4;
                a.StrokeWidth = 1.0;
                a.GlowStrength = 0.15;
                a.StateColors = new StateColorsConfig
                {
                    Full = "#4ADE80",
                    Normal = "#60A5FA",
                    Low = "#FBBF24",
                    Critical = "#F87171",
                    Charging = "#38BDF8",
                    Disconnected = "#64748B",
                    Unknown = "#94A3B8"
                };
                break;

            case "High Contrast":
                a.PresetName = presetName;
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
                break;

            default: // Blocky Industrial
                a.PresetName = "Blocky Industrial";
                a.Material = WindowMaterial.Mica;
                a.TintColor = "#12141A";
                a.TintOpacity = 0.85;
                a.CornerRadius = 2;
                a.StrokeWidth = 1.0;
                a.GlowStrength = 0.0;
                a.StateColors = new StateColorsConfig();
                break;
        }
    }
}
