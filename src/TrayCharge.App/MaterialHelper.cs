using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using TrayCharge.Core.Config;

namespace TrayCharge.App;

public static class MaterialHelper
{
    public static void Apply(Window window, AppearanceConfig a)
    {
        var hints = a.Material switch
        {
            WindowMaterial.Mica or WindowMaterial.MicaAlt =>
                new[] { WindowTransparencyLevel.Mica, WindowTransparencyLevel.AcrylicBlur, WindowTransparencyLevel.None },
            WindowMaterial.Acrylic =>
                new[] { WindowTransparencyLevel.AcrylicBlur, WindowTransparencyLevel.Blur, WindowTransparencyLevel.None },
            WindowMaterial.Blur =>
                new[] { WindowTransparencyLevel.Blur, WindowTransparencyLevel.None },
            WindowMaterial.Clear =>
                new[] { WindowTransparencyLevel.Transparent },
            _ =>
                new[] { WindowTransparencyLevel.None }
        };

        window.TransparencyLevelHint = hints;

        var baseColor = Color.TryParse(a.TintColor, out var c) ? c : Color.Parse("#12141A");
        var actual = window.ActualTransparencyLevel;
        var alpha = (a.Material == WindowMaterial.Opaque || actual == WindowTransparencyLevel.None)
            ? (byte)255
            : (byte)Math.Clamp((int)(a.TintOpacity * 255), 10, 255);

        window.Background = new SolidColorBrush(Color.FromArgb(alpha, baseColor.R, baseColor.G, baseColor.B));
    }
}
