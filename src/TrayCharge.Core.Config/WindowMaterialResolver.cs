namespace TrayCharge.Core.Config;

/// <summary>
/// Operating-system families the transparency resolver distinguishes. Kept
/// platform-neutral so the rules stay unit-testable without a UI stack.
/// </summary>
public enum MaterialPlatform
{
    Windows,
    Mac,
    Linux
}

/// <summary>
/// Platform-neutral transparency capability. UI layers map these onto their
/// framework enum (e.g. Avalonia's <c>WindowTransparencyLevel</c>, which on
/// macOS is backed by <c>NSVisualEffectView</c> vibrancy, on Windows 11 by
/// Mica/acrylic, and on Linux compositors by generic blur).
/// </summary>
public enum TransparencyRequest
{
    /// <summary>No transparency; the window paints an opaque background.</summary>
    None,
    /// <summary>Native blur/vibrancy (macOS NSVisualEffectView, compositor blur).</summary>
    Blur,
    /// <summary>Acrylic-style blur; falls back to plain blur where unsupported.</summary>
    Acrylic,
    /// <summary>Wallpaper-tinted Mica (Windows 11 only).</summary>
    Mica,
    /// <summary>Fully transparent window background.</summary>
    Transparent
}

/// <summary>
/// Pure resolution of the user's <see cref="WindowMaterial"/> preference into an
/// ordered list of transparency levels the platform can actually deliver, plus
/// the tint-alpha rule for the overlay brush drawn on top of the effect.
/// </summary>
public static class WindowMaterialResolver
{
    /// <summary>
    /// Returns the transparency levels to hint, in preference order. The list
    /// always ends with <see cref="TransparencyRequest.None"/> so the window
    /// degrades to opaque instead of disappearing when no effect is available.
    /// macOS never receives <see cref="TransparencyRequest.Mica"/>: Avalonia maps
    /// it there inconsistently, while Acrylic/Blur reliably select an
    /// NSVisualEffectView vibrancy material.
    /// </summary>
    public static IReadOnlyList<TransparencyRequest> Resolve(WindowMaterial material, MaterialPlatform platform)
    {
        switch (material)
        {
            case WindowMaterial.Mica:
            case WindowMaterial.MicaAlt:
                return platform switch
                {
                    MaterialPlatform.Windows => [TransparencyRequest.Mica, TransparencyRequest.Acrylic, TransparencyRequest.Blur, TransparencyRequest.None],
                    MaterialPlatform.Mac => [TransparencyRequest.Acrylic, TransparencyRequest.Blur, TransparencyRequest.None],
                    _ => [TransparencyRequest.Blur, TransparencyRequest.None]
                };
            case WindowMaterial.Acrylic:
                return platform switch
                {
                    MaterialPlatform.Linux => [TransparencyRequest.Blur, TransparencyRequest.None],
                    _ => [TransparencyRequest.Acrylic, TransparencyRequest.Blur, TransparencyRequest.None]
                };
            case WindowMaterial.Blur:
                return [TransparencyRequest.Blur, TransparencyRequest.None];
            case WindowMaterial.Clear:
                return [TransparencyRequest.Transparent, TransparencyRequest.None];
            case WindowMaterial.Opaque:
            default:
                return [TransparencyRequest.None];
        }
    }

    /// <summary>
    /// Alpha (0-255) for the tint overlay brush. Opaque windows and windows that
    /// failed to acquire any transparency level get a fully opaque fill; effect
    /// windows get the configured tint so the vibrancy/Mica shows through.
    /// The result is clamped so the tint stays visible (min 10) but never fully
    /// hides the effect (max 255 only for the two opaque cases above).
    /// </summary>
    public static byte ComputeTintAlpha(WindowMaterial material, TransparencyRequest actual, double tintOpacity)
    {
        if (material == WindowMaterial.Opaque || actual == TransparencyRequest.None)
            return 255;
        if (double.IsNaN(tintOpacity) || tintOpacity <= 0)
            return 10;
        return (byte)Math.Clamp((int)(tintOpacity * 255), 10, 255);
    }
}
