using SkiaSharp;
using TrayCharge.Core.Devices;

namespace TrayCharge.Core.Tray;

public static class IconLibrary
{
    /// <summary>
    /// Draws a blocky minimalist silhouette for the given device category inside <paramref name="bounds"/>.
    /// </summary>
    public static void DrawCategoryGlyph(SKCanvas canvas, DeviceCategory category, SKRect bounds, SKPaint paint)
    {
        var w = bounds.Width;
        var h = bounds.Height;
        var x = bounds.Left;
        var y = bounds.Top;

        switch (category)
        {
            case DeviceCategory.Mouse:
                canvas.DrawRoundRect(x + w * 0.25f, y + h * 0.08f, w * 0.50f, h * 0.84f, w * 0.22f, w * 0.22f, paint);
                using (var cut = new SKPaint { Color = SKColors.Transparent, BlendMode = SKBlendMode.Clear, IsAntialias = paint.IsAntialias })
                {
                    canvas.DrawRect(x + w * 0.46f, y + h * 0.22f, w * 0.08f, h * 0.20f, cut);
                }
                break;

            case DeviceCategory.Keyboard:
                canvas.DrawRect(x + w * 0.06f, y + h * 0.25f, w * 0.88f, h * 0.50f, paint);
                using (var cut = new SKPaint { Color = SKColors.Transparent, BlendMode = SKBlendMode.Clear })
                {
                    for (int r = 0; r < 2; r++)
                    for (int c = 0; c < 4; c++)
                        canvas.DrawRect(x + w * (0.14f + c * 0.19f), y + h * (0.34f + r * 0.18f), w * 0.12f, h * 0.10f, cut);
                }
                break;

            case DeviceCategory.Gamepad:
                canvas.DrawRoundRect(x + w * 0.08f, y + h * 0.24f, w * 0.84f, h * 0.44f, w * 0.14f, w * 0.14f, paint);
                canvas.DrawRect(x + w * 0.10f, y + h * 0.52f, w * 0.22f, h * 0.24f, paint);
                canvas.DrawRect(x + w * 0.68f, y + h * 0.52f, w * 0.22f, h * 0.24f, paint);
                break;

            case DeviceCategory.Headset:
                using (var arcPaint = new SKPaint
                {
                    Color = paint.Color, Style = SKPaintStyle.Stroke,
                    StrokeWidth = Math.Max(1.5f, w * 0.12f), IsAntialias = paint.IsAntialias
                })
                {
                    canvas.DrawArc(new SKRect(x + w * 0.16f, y + h * 0.10f, x + w * 0.84f, y + h * 0.78f), 180, 180, false, arcPaint);
                }
                canvas.DrawRect(x + w * 0.12f, y + h * 0.46f, w * 0.20f, h * 0.34f, paint);
                canvas.DrawRect(x + w * 0.68f, y + h * 0.46f, w * 0.20f, h * 0.34f, paint);
                break;

            case DeviceCategory.EarbudLeft:
            case DeviceCategory.EarbudRight:
                canvas.DrawOval(new SKRect(x + w * 0.28f, y + h * 0.12f, x + w * 0.72f, y + h * 0.52f), paint);
                canvas.DrawRect(x + w * 0.42f, y + h * 0.46f, w * 0.16f, h * 0.40f, paint);
                break;

            case DeviceCategory.Case:
                canvas.DrawRoundRect(x + w * 0.14f, y + h * 0.20f, w * 0.72f, h * 0.60f, w * 0.18f, w * 0.18f, paint);
                using (var cut = new SKPaint { Color = SKColors.Transparent, BlendMode = SKBlendMode.Clear })
                {
                    canvas.DrawRect(x + w * 0.14f, y + h * 0.46f, w * 0.72f, Math.Max(1f, h * 0.05f), cut);
                }
                break;

            case DeviceCategory.Laptop:
                canvas.DrawRect(x + w * 0.16f, y + h * 0.18f, w * 0.68f, h * 0.48f, paint);
                canvas.DrawRect(x + w * 0.06f, y + h * 0.70f, w * 0.88f, h * 0.12f, paint);
                break;

            case DeviceCategory.Stylus:
                using (var path = new SKPath())
                {
                    path.MoveTo(x + w * 0.78f, y + h * 0.10f);
                    path.LineTo(x + w * 0.90f, y + h * 0.22f);
                    path.LineTo(x + w * 0.30f, y + h * 0.82f);
                    path.LineTo(x + w * 0.12f, y + h * 0.88f);
                    path.LineTo(x + w * 0.18f, y + h * 0.70f);
                    path.Close();
                    canvas.DrawPath(path, paint);
                }
                break;

            default: // Battery silhouette
                canvas.DrawRect(x + w * 0.24f, y + h * 0.20f, w * 0.52f, h * 0.68f, paint);
                canvas.DrawRect(x + w * 0.36f, y + h * 0.10f, w * 0.28f, h * 0.10f, paint);
                break;
        }
    }

    public static void DrawBolt(SKCanvas canvas, SKRect bounds, SKColor color, bool antialias)
    {
        var x = bounds.Left;
        var y = bounds.Top;
        var w = bounds.Width;
        var h = bounds.Height;
        using var path = new SKPath();
        path.MoveTo(x + w * 0.58f, y + h * 0.05f);
        path.LineTo(x + w * 0.22f, y + h * 0.55f);
        path.LineTo(x + w * 0.50f, y + h * 0.55f);
        path.LineTo(x + w * 0.40f, y + h * 0.95f);
        path.LineTo(x + w * 0.78f, y + h * 0.43f);
        path.LineTo(x + w * 0.50f, y + h * 0.43f);
        path.Close();

        using var outline = new SKPaint { Color = SKColors.Black.WithAlpha(200), Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(1f, w * 0.14f), IsAntialias = antialias };
        using var fill = new SKPaint { Color = color, Style = SKPaintStyle.Fill, IsAntialias = antialias };
        canvas.DrawPath(path, outline);
        canvas.DrawPath(path, fill);
    }
}

public static class CustomIconLoader
{
    public static SKBitmap? TryLoad(string? path, DiagnosticsLog? log, out string? repairMessage)
    {
        repairMessage = null;
        if (string.IsNullOrWhiteSpace(path)) return null;

        if (!File.Exists(path))
        {
            repairMessage = $"Auto-repaired: custom icon '{path}' not found; using built-in icon.";
            log?.Warn("CustomIconLoader", repairMessage);
            return null;
        }

        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".svg")
        {
            // TODO(M3): Add Svg.Skia package to rasterize custom SVG icons.
            repairMessage = "SVG not supported yet, using built-in icon.";
            log?.Warn("CustomIconLoader", $"{repairMessage} ({path})");
            return null;
        }

        try
        {
            return SKBitmap.Decode(path);
        }
        catch (Exception ex)
        {
            repairMessage = $"Auto-repaired: failed to decode icon '{Path.GetFileName(path)}'; using built-in.";
            log?.Warn("CustomIconLoader", $"{repairMessage} ({ex.Message})");
            return null;
        }
    }
}
