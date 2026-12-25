namespace TrayCharge.Core.Config;

/// <summary>
/// A complete, self-contained look-and-feel package: icon style, percentage visibility,
/// window material/tint, and the full state-color palette. Themes are modelled on the
/// reference examples (Win11 tray, dark ring gauge, per-device colors, classic ramp,
/// blocky badge, monochrome line glyph). Users can clone any theme and edit its colors.
/// </summary>
public sealed class UserTheme
{
    /// <summary>Stable id (built-ins use "builtin:&lt;name&gt;"; customs use "custom:&lt;guid&gt;" or imported ids).</summary>
    public string Id { get; set; } = "";
    public string Name { get; set; } = "Untitled";
    public string Description { get; set; } = "";
    /// <summary>Built-in themes cannot be overwritten, only cloned into a custom theme.</summary>
    public bool BuiltIn { get; set; }

    public IconStyle DefaultStyle { get; set; } = IconStyle.SolidBar;
    public bool ShowPercent { get; set; } = true;

    /// <summary>
    /// When true, applying this theme switches every group to device-shaped icon variants
    /// (glyph + fill treatment) instead of plain battery containers.
    /// </summary>
    public bool DeviceShapes { get; set; }

    public WindowMaterial Material { get; set; } = WindowMaterial.Mica;
    public string TintColor { get; set; } = "#12141A";
    public double TintOpacity { get; set; } = 0.85;
    public int CornerRadius { get; set; } = 2;
    public double StrokeWidth { get; set; } = 1.0;
    public double GlowStrength { get; set; } = 0.0;
    public bool PixelSnap { get; set; } = true;

    public StateColorsConfig StateColors { get; set; } = new();

    /// <summary>Captures the current appearance + palette from a config into a new theme (built-in = false).</summary>
    public static UserTheme CaptureFrom(AppConfig cfg, string name, bool builtIn = false)
    {
        var a = cfg.Appearance;
        return new UserTheme
        {
            BuiltIn = builtIn,
            Name = name,
            DefaultStyle = a.DefaultStyle,
            ShowPercent = cfg.Groups.Count > 0 ? cfg.Groups[0].ShowPercent : a.DefaultShowPercent,
            DeviceShapes = cfg.Groups.Count > 0 ? cfg.Groups[0].UseDeviceIcon : a.DefaultUseDeviceIcon,
            Material = a.Material,
            TintColor = a.TintColor,
            TintOpacity = a.TintOpacity,
            CornerRadius = a.CornerRadius,
            StrokeWidth = a.StrokeWidth,
            GlowStrength = a.GlowStrength,
            PixelSnap = a.PixelSnap,
            StateColors = CloneColors(a.StateColors)
        };
    }

    /// <summary>Applies the theme's appearance + palette to a config (does not touch groups; use <see cref="ThemeLibrary.Apply"/> for that).</summary>
    public void ApplyToAppearance(AppearanceConfig a)
    {
        a.DefaultStyle = DefaultStyle;
        a.DefaultShowPercent = ShowPercent;
        a.DefaultUseDeviceIcon = DeviceShapes;
        a.Material = Material;
        a.TintColor = TintColor;
        a.TintOpacity = TintOpacity;
        a.CornerRadius = CornerRadius;
        a.StrokeWidth = StrokeWidth;
        a.GlowStrength = GlowStrength;
        a.PixelSnap = PixelSnap;
        a.StateColors = CloneColors(StateColors);
        a.ThemeId = Id;
        a.PresetName = Name;
    }

    public UserTheme Clone(string newName, string? newId = null)
    {
        return new UserTheme
        {
            Id = newId ?? ($"custom:{Guid.NewGuid():N}"[..14]),
            Name = newName,
            Description = Description,
            BuiltIn = false,
            DefaultStyle = DefaultStyle,
            ShowPercent = ShowPercent,
            DeviceShapes = DeviceShapes,
            Material = Material,
            TintColor = TintColor,
            TintOpacity = TintOpacity,
            CornerRadius = CornerRadius,
            StrokeWidth = StrokeWidth,
            GlowStrength = GlowStrength,
            PixelSnap = PixelSnap,
            StateColors = CloneColors(StateColors)
        };
    }

    public static StateColorsConfig CloneColors(StateColorsConfig c) => new()
    {
        Full = c.Full,
        Normal = c.Normal,
        Low = c.Low,
        Critical = c.Critical,
        Charging = c.Charging,
        Disconnected = c.Disconnected,
        Unknown = c.Unknown,
        UseLevelRamp = c.UseLevelRamp,
        RampRed = c.RampRed,
        RampOrange = c.RampOrange,
        RampYellow = c.RampYellow,
        RampLime = c.RampLime,
        RampGreen = c.RampGreen
    };
}
