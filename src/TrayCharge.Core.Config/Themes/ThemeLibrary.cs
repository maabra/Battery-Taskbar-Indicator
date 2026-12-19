using System.Text.Json;
using System.Text.RegularExpressions;

namespace TrayCharge.Core.Config;

/// <summary>
/// The theme registry: built-in themes (one per reference example, plus palette
/// variations) and user custom themes stored as JSON in the app's themes folder.
/// Users can clone any theme, edit its colors, rename/delete/import/export customs.
/// </summary>
public static partial class ThemeLibrary
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };

    [GeneratedRegex("^#[0-9A-Fa-f]{6}([0-9A-Fa-f]{2})?$")]
    private static partial Regex HexColor();

    // ---------- Built-in themes ----------

    public static IReadOnlyList<UserTheme> BuiltIns { get; } = BuildBuiltIns();

    private static UserTheme Builtin(string name, string description, IconStyle style, bool showPercent,
        WindowMaterial material, string tint, double tintOpacity, int radius, double stroke, double glow,
        StateColorsConfig colors, bool pixelSnap = true, bool deviceShapes = false)
        => new()
        {
            Id = "builtin:" + name.ToLowerInvariant().Replace(' ', '-'),
            Name = name,
            Description = description,
            BuiltIn = true,
            DefaultStyle = style,
            ShowPercent = showPercent,
            DeviceShapes = deviceShapes,
            Material = material,
            TintColor = tint,
            TintOpacity = tintOpacity,
            CornerRadius = radius,
            StrokeWidth = stroke,
            GlowStrength = glow,
            PixelSnap = pixelSnap,
            StateColors = colors
        };

    private static StateColorsConfig Ramp(string red, string orange, string yellow, string lime, string green) => new()
    {
        RampRed = red, RampOrange = orange, RampYellow = yellow, RampLime = lime, RampGreen = green,
        UseLevelRamp = true
    };

    private static List<UserTheme> BuildBuiltIns() =>
    [
        // "main example.jpg" — Win11 tray pill battery
        Builtin("Win11 Classic", "Windows 11 tray pill battery (main example)", IconStyle.Win11, showPercent: true,
            WindowMaterial.Opaque, "#202020", 0.96, 4, 1.25, 0.0,
            new StateColorsConfig { Full = "#4CC26B", Normal = "#4CC26B", Low = "#FFB900", Critical = "#FF4343", Charging = "#4CC26B", Disconnected = "#8A8A8A", Unknown = "#8A8A8A" }),

        // "screenshot.png" — monochrome line glyphs with inline percentage
        Builtin("Win11 Line", "Monochrome line glyphs + inline percent (taskbar screenshot)", IconStyle.TaskbarMinimal, showPercent: true,
            WindowMaterial.Opaque, "#1A1A1A", 0.94, 0, 0.0, 0.0,
            new StateColorsConfig { Full = "#FFFFFF", Normal = "#EDEDED", Low = "#D6D6D6", Critical = "#BFBFBF", Charging = "#FFFFFF", Disconnected = "#6E6E6E", Unknown = "#8A8A8A" }, pixelSnap: true),

        // "battery.png" — purple badge tile
        Builtin("Win11 Badge", "Rounded badge tile with number inside (battery.png)", IconStyle.Badge, showPercent: true,
            WindowMaterial.Mica, "#17141F", 0.90, 6, 0.0, 0.10,
            new StateColorsConfig { Full = "#7C5CFC", Normal = "#7C5CFC", Low = "#F5A623", Critical = "#E2231A", Charging = "#7C5CFC", Disconnected = "#52525E", Unknown = "#6E6E7A" }),

        // variation of the badge tile
        Builtin("Win11 Badge — Emerald", "Badge tile variation, emerald accent", IconStyle.Badge, showPercent: true,
            WindowMaterial.Mica, "#101A16", 0.90, 6, 0.0, 0.10,
            new StateColorsConfig { Full = "#2FBF71", Normal = "#2FBF71", Low = "#F5A623", Critical = "#E2231A", Charging = "#2FBF71", Disconnected = "#4A5550", Unknown = "#6E7A74" }),

        // "images.jpg" row 1 — colorful gradient-filled batteries
        Builtin("Classic Ramp", "Gradient-filled batteries, red→green (images.jpg)", IconStyle.SolidBar, showPercent: true,
            WindowMaterial.Mica, "#12141A", 0.85, 2, 1.0, 0.0,
            Ramp("#F01D26", "#F67D20", "#FAB043", "#A9CF3C", "#3AB349")),

        Builtin("Classic Ramp — Pastel", "Soft pastel ramp variation", IconStyle.SolidBar, showPercent: true,
            WindowMaterial.Mica, "#15161C", 0.85, 2, 1.0, 0.0,
            Ramp("#FF6B6B", "#FFA94D", "#FFD43B", "#C0EB75", "#69DB7C")),

        // "images.jpg" row 2 — monochrome filled batteries
        Builtin("Classic Mono", "Monochrome filled batteries (images.jpg row 2)", IconStyle.SolidBar, showPercent: true,
            WindowMaterial.Mica, "#101114", 0.90, 2, 1.0, 0.0,
            new StateColorsConfig { Full = "#F5F5F5", Normal = "#E0E0E0", Low = "#C2C2C2", Critical = "#A3A3A3", Charging = "#FFFFFF", Disconnected = "#525252", Unknown = "#737373" }),

        // "main example 3.jpg" — black rounded-square tiles with the number
        Builtin("Blocky Badge", "Black rounded tiles with bold number (main example 3)", IconStyle.Badge, showPercent: true,
            WindowMaterial.Opaque, "#0A0B0E", 0.94, 2, 0.0, 0.0,
            new StateColorsConfig { Full = "#101114", Normal = "#101114", Low = "#101114", Critical = "#C42B1C", Charging = "#101114", Disconnected = "#101114", Unknown = "#2A2C31" }),

        // "main example1.jpg" — dark taskbar ring gauges
        Builtin("Dark Ring", "Ring gauge around device silhouettes (main example 1)", IconStyle.SilhouetteRing, showPercent: true,
            WindowMaterial.Mica, "#10131A", 0.88, 8, 1.0, 0.05,
            new StateColorsConfig { Full = "#FFFFFF", Normal = "#FFFFFF", Low = "#F5A623", Critical = "#E2231A", Charging = "#22C55E", Disconnected = "#6B7280", Unknown = "#9CA3AF" }),

        Builtin("Dark Ring — Mono", "Single-hue ring gauge variation", IconStyle.SilhouetteRing, showPercent: true,
            WindowMaterial.Mica, "#0D0F14", 0.90, 8, 1.0, 0.05,
            new StateColorsConfig { Full = "#4CC26B", Normal = "#4CC26B", Low = "#FFB900", Critical = "#FF4343", Charging = "#4CC26B", Disconnected = "#565D6B", Unknown = "#7C8494" }),

        // "main example 2.jpg" — one colored icon per device + percent
        Builtin("Per-Device Color", "Colored silhouettes + percent, level ramp (main example 2)", IconStyle.SilhouetteNumeric, showPercent: true,
            WindowMaterial.Mica, "#0B0E14", 0.90, 2, 1.0, 0.0,
            Ramp("#F01D26", "#F67D20", "#FAB043", "#A9CF3C", "#3AB349")),

        // Device-shaped variants: glyphs for mice/keyboards/headsets/pads/buds/cases with the
        // style's fill treatment attached (bar, ring, numeric) instead of plain batteries.
        Builtin("Device Glyphs — Ramp", "Device glyphs + level-colored fill bars", IconStyle.SolidBar, showPercent: true,
            WindowMaterial.Mica, "#12141A", 0.85, 2, 1.0, 0.0,
            Ramp("#F01D26", "#F67D20", "#FAB043", "#A9CF3C", "#3AB349"), deviceShapes: true),

        Builtin("Device Glyphs — Mono", "Monochrome device glyphs + white fill bars", IconStyle.SolidBar, showPercent: true,
            WindowMaterial.Mica, "#101114", 0.90, 2, 1.0, 0.0,
            new StateColorsConfig { Full = "#F5F5F5", Normal = "#E0E0E0", Low = "#C2C2C2", Critical = "#A3A3A3", Charging = "#FFFFFF", Disconnected = "#525252", Unknown = "#737373" }, deviceShapes: true),

        Builtin("Device Glyphs — Ring", "Device glyphs inside ring gauges", IconStyle.SilhouetteRing, showPercent: true,
            WindowMaterial.Mica, "#10131A", 0.88, 8, 1.0, 0.05,
            new StateColorsConfig { Full = "#FFFFFF", Normal = "#FFFFFF", Low = "#F5A623", Critical = "#E2231A", Charging = "#22C55E", Disconnected = "#6B7280", Unknown = "#9CA3AF" }, deviceShapes: true),

        Builtin("Cyber Neon", "Neon glow ring style", IconStyle.Ring, showPercent: true,
            WindowMaterial.Acrylic, "#0B0E17", 0.80, 1, 1.0, 0.6,
            new StateColorsConfig { Full = "#00F5A0", Normal = "#00D9F5", Low = "#FFE600", Critical = "#FF2A6D", Charging = "#B517FF", Disconnected = "#4A5568", Unknown = "#718096" }),

        Builtin("High Contrast", "Pure primary colors on black, Win11 glyph", IconStyle.Win11, showPercent: true,
            WindowMaterial.Opaque, "#000000", 1.0, 0, 1.5, 0.0,
            new StateColorsConfig { Full = "#00FF00", Normal = "#00FFFF", Low = "#FFFF00", Critical = "#FF0000", Charging = "#FFFFFF", Disconnected = "#808080", Unknown = "#C0C0C0" }),

        Builtin("Blocky Industrial", "Default: solid bars, dark slate", IconStyle.SolidBar, showPercent: true,
            WindowMaterial.Mica, "#12141A", 0.85, 2, 1.0, 0.0,
            new StateColorsConfig())
    ];

    public static UserTheme? Find(string? id)
        => id is null ? null : BuiltIns.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.Ordinal));

    // ---------- Custom themes ----------

    public static List<UserTheme> LoadCustom(string themesDir)
    {
        var list = new List<UserTheme>();
        if (!Directory.Exists(themesDir)) return list;
        foreach (var file in Directory.EnumerateFiles(themesDir, "*.json", SearchOption.TopDirectoryOnly))
        {
            try
            {
                var theme = JsonSerializer.Deserialize<UserTheme>(RemapLegacyStyleNames(File.ReadAllText(file)), JsonOptions);
                if (theme is null) continue;
                theme.BuiltIn = false;
                Sanitize(theme, file);
                list.Add(theme);
            }
            catch
            {
                // Corrupt theme file: skip it rather than crash the app.
            }
        }
        return list.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static void SaveCustom(UserTheme theme, string themesDir)
    {
        Directory.CreateDirectory(themesDir);
        Sanitize(theme, null);
        if (string.IsNullOrEmpty(theme.Id) || !theme.Id.StartsWith("custom:", StringComparison.Ordinal))
            theme.Id = "custom:" + Guid.NewGuid().ToString("N")[..10];
        var safe = SafeFileName(theme.Name);
        var path = Path.Combine(themesDir, safe + ".json");
        // Avoid clobbering a different theme that happens to share a display name.
        if (File.Exists(path))
        {
            try
            {
                var existing = JsonSerializer.Deserialize<UserTheme>(File.ReadAllText(path), JsonOptions);
                if (existing is not null && !string.Equals(existing.Id, theme.Id, StringComparison.Ordinal))
                    path = Path.Combine(themesDir, safe + "-" + theme.Id[^6..] + ".json");
            }
            catch { /* overwrite path stays */ }
        }
        File.WriteAllText(path, JsonSerializer.Serialize(theme, JsonOptions));
    }

    public static bool DeleteCustom(UserTheme theme, string themesDir)
    {
        if (theme.BuiltIn) return false;
        if (!Directory.Exists(themesDir)) return false;
        foreach (var file in Directory.EnumerateFiles(themesDir, "*.json", SearchOption.TopDirectoryOnly))
        {
            try
            {
                var existing = JsonSerializer.Deserialize<UserTheme>(File.ReadAllText(file), JsonOptions);
                if (existing is not null && string.Equals(existing.Id, theme.Id, StringComparison.Ordinal))
                {
                    File.Delete(file);
                    return true;
                }
            }
            catch { /* unreadable file, skip */ }
        }
        return false;
    }

    /// <summary>Imports a theme JSON file into the custom themes folder. Returns the sanitized theme or null on failure.</summary>
    public static UserTheme? Import(string sourcePath, string themesDir)
    {
        try
        {
            var theme = JsonSerializer.Deserialize<UserTheme>(RemapLegacyStyleNames(File.ReadAllText(sourcePath)), JsonOptions);
            if (theme is null) return null;
            theme.BuiltIn = false;
            theme.Id = "custom:" + Guid.NewGuid().ToString("N")[..10]; // always a fresh identity
            Sanitize(theme, sourcePath);
            SaveCustom(theme, themesDir);
            return theme;
        }
        catch
        {
            return null;
        }
    }

    public static void Export(UserTheme theme, string destinationPath)
        => File.WriteAllText(destinationPath, JsonSerializer.Serialize(theme, JsonOptions));

    /// <summary>
    /// Theme JSON predating the style cleanup may contain removed style names
    /// ("Segmented" / "BadgeOutline"); map them to their replacements so old themes still load.
    /// </summary>
    private static string RemapLegacyStyleNames(string json)
        => json
            .Replace("\"Segmented\"", "\"SolidBar\"", StringComparison.Ordinal)
            .Replace("\"BadgeOutline\"", "\"Badge\"", StringComparison.Ordinal);

    // ---------- Apply ----------

    /// <summary>Applies a theme to the config: appearance + palette, and style/percent to every group.</summary>
    public static void Apply(AppConfig cfg, UserTheme theme)
    {
        theme.ApplyToAppearance(cfg.Appearance);
        foreach (var g in cfg.Groups)
        {
            g.Style = theme.DefaultStyle;
            g.ShowPercent = theme.ShowPercent;
            g.UseDeviceIcon = theme.DeviceShapes;
        }
    }

    // ---------- Sanitizing ----------

    private static void Sanitize(UserTheme t, string? sourceFile)
    {
        if (string.IsNullOrWhiteSpace(t.Name))
            t.Name = Path.GetFileNameWithoutExtension(sourceFile ?? "Theme");
        t.Name = t.Name.Trim();
        if (t.Name.Length > 48) t.Name = t.Name[..48];

        if (string.IsNullOrEmpty(t.Id) || !t.Id.StartsWith("custom:", StringComparison.Ordinal) || t.Id.Length < 8)
            t.Id = "custom:" + Guid.NewGuid().ToString("N")[..10];

        t.Description ??= "";
        if (t.Description.Length > 200) t.Description = t.Description[..200];

        if (!Enum.IsDefined(t.DefaultStyle)) t.DefaultStyle = IconStyle.SolidBar;
        if (!Enum.IsDefined(t.Material)) t.Material = WindowMaterial.Mica;

        t.StateColors ??= new StateColorsConfig();
        var c = t.StateColors;
        c.Full = FixColor(c.Full, "#3DDC84");
        c.Normal = FixColor(c.Normal, "#3DA5FF");
        c.Low = FixColor(c.Low, "#FFB020");
        c.Critical = FixColor(c.Critical, "#FF4D4F");
        c.Charging = FixColor(c.Charging, "#00E5FF");
        c.Disconnected = FixColor(c.Disconnected, "#6B7280");
        c.Unknown = FixColor(c.Unknown, "#9CA3AF");
        c.RampRed = FixColor(c.RampRed, "#F01D26");
        c.RampOrange = FixColor(c.RampOrange, "#F67D20");
        c.RampYellow = FixColor(c.RampYellow, "#FAB043");
        c.RampLime = FixColor(c.RampLime, "#A9CF3C");
        c.RampGreen = FixColor(c.RampGreen, "#3AB349");
        t.TintColor = FixColor(t.TintColor, "#12141A");

        t.TintOpacity = Math.Clamp(t.TintOpacity, 0.0, 1.0);
        t.CornerRadius = Math.Clamp(t.CornerRadius, 0, 24);
        t.StrokeWidth = Math.Clamp(t.StrokeWidth, 0.0, 4.0);
        t.GlowStrength = Math.Clamp(t.GlowStrength, 0.0, 1.0);
    }

    private static string FixColor(string? value, string fallback)
        => string.IsNullOrWhiteSpace(value) || !HexColor().IsMatch(value) ? fallback : value;

    private static string SafeFileName(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '-');
        name = name.Trim().TrimEnd('.');
        return string.IsNullOrEmpty(name) ? "theme" : name;
    }
}
