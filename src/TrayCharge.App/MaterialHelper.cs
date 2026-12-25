using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using TrayCharge.Core.Config;

namespace TrayCharge.App;

/// <summary>
/// Applies the configured window material (Mica, acrylic, blur, clear or opaque) to a window.
/// </summary>
/// <remarks>
/// The preference-to-level mapping lives in <see cref="WindowMaterialResolver"/> (Core.Config,
/// unit-tested). On macOS Avalonia delivers the Acrylic and Blur hints through a native
/// <c>NSVisualEffectView</c>; the tint brush is drawn over the effect.
/// <para>
/// The tint alpha depends on <see cref="TopLevel.ActualTransparencyLevel"/>, which the platform
/// only settles after the window is shown and can change later (the user turns transparency off).
/// Each window therefore gets one permanent handler that repaints with its latest settings.
/// </para>
/// </remarks>
public static class MaterialHelper
{
    private static readonly ConditionalWeakTable<Window, AppearanceConfig> Applied = new();

    public static void Apply(Window window, AppearanceConfig a)
    {
        var platform = OperatingSystem.IsMacOS() ? MaterialPlatform.Mac
            : OperatingSystem.IsWindows() ? MaterialPlatform.Windows
            : MaterialPlatform.Linux;

        if (!Applied.TryGetValue(window, out _)) window.PropertyChanged += OnWindowPropertyChanged;
        Applied.AddOrUpdate(window, a);

        var hint = WindowMaterialResolver.Resolve(a.Material, platform).Select(MapLevel).ToArray();
        if (!window.TransparencyLevelHint.SequenceEqual(hint)) window.TransparencyLevelHint = hint;
        UpdateBackground(window, a);
    }

    private static void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == TopLevel.ActualTransparencyLevelProperty && sender is Window window && Applied.TryGetValue(window, out var a))
            UpdateBackground(window, a);
    }

    private static void UpdateBackground(Window window, AppearanceConfig a)
    {
        var baseColor = Color.TryParse(a.TintColor, out var c) ? c : Color.Parse("#12141A");
        var alpha = WindowMaterialResolver.ComputeTintAlpha(a.Material, MapRequest(window.ActualTransparencyLevel), a.TintOpacity);
        window.Background = new SolidColorBrush(Color.FromArgb(alpha, baseColor.R, baseColor.G, baseColor.B));
    }

    // WindowTransparencyLevel is a record struct, not an enum, so these use equality chains.
    private static WindowTransparencyLevel MapLevel(TransparencyRequest request) => request switch
    {
        TransparencyRequest.Mica => WindowTransparencyLevel.Mica,
        TransparencyRequest.Acrylic => WindowTransparencyLevel.AcrylicBlur,
        TransparencyRequest.Blur => WindowTransparencyLevel.Blur,
        TransparencyRequest.Transparent => WindowTransparencyLevel.Transparent,
        _ => WindowTransparencyLevel.None
    };

    private static TransparencyRequest MapRequest(WindowTransparencyLevel level)
    {
        if (level == WindowTransparencyLevel.Mica) return TransparencyRequest.Mica;
        if (level == WindowTransparencyLevel.AcrylicBlur) return TransparencyRequest.Acrylic;
        if (level == WindowTransparencyLevel.Blur) return TransparencyRequest.Blur;
        if (level == WindowTransparencyLevel.Transparent) return TransparencyRequest.Transparent;
        return TransparencyRequest.None;
    }
}
