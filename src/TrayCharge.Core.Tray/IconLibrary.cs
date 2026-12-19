using SkiaSharp;
using Svg.Skia;
using System.Xml;
using System.Xml.Linq;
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
        try
        {
            if (ext == ".svg")
                return TryLoadSvg(path);

            return SKBitmap.Decode(path);
        }
        catch (Exception ex)
        {
            repairMessage = $"Auto-repaired: failed to decode icon '{Path.GetFileName(path)}'; using built-in.";
            log?.Warn("CustomIconLoader", $"{repairMessage} ({ex.Message})");
            return null;
        }
    }

    private static SKBitmap? TryLoadSvg(string path)
    {
        const int maxFileBytes = 2 * 1024 * 1024;
        const int maxElements = 20_000;
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length == 0 || bytes.Length > maxFileBytes)
            throw new InvalidDataException("SVG file is empty or exceeds the 2 MB limit.");

        var xmlSettings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = maxFileBytes,
            MaxCharactersFromEntities = 0
        };

        XDocument document;
        using (var input = new MemoryStream(bytes, writable: false))
        using (var reader = XmlReader.Create(input, xmlSettings))
            document = XDocument.Load(reader, LoadOptions.None);

        var root = document.Root;
        if (root?.Name.LocalName != "svg")
            throw new InvalidDataException("The file does not contain an SVG root element.");
        if (root.DescendantsAndSelf().Take(maxElements + 1).Count() > maxElements)
            throw new InvalidDataException("SVG contains too many elements.");

        foreach (var element in root.DescendantsAndSelf())
        {
            if (element.Name.LocalName.Equals("script", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Script content is not allowed in custom SVG icons.");

            foreach (var attribute in element.Attributes())
            {
                if (attribute.Name.LocalName.StartsWith("on", StringComparison.OrdinalIgnoreCase) &&
                    attribute.Name.LocalName.Length > 2)
                    throw new InvalidDataException("SVG event handlers are not allowed in custom icons.");

                if (attribute.Name.LocalName.Equals("base", StringComparison.OrdinalIgnoreCase) &&
                    attribute.Name.Namespace == XNamespace.Xml)
                    throw new InvalidDataException("External XML base references are not allowed in custom SVG icons.");

                if (attribute.Name.LocalName.Equals("href", StringComparison.OrdinalIgnoreCase) &&
                    !attribute.Value.TrimStart().StartsWith('#'))
                    throw new InvalidDataException("External SVG references are not allowed in custom icons.");

                if (ContainsExternalCssReference(attribute.Value))
                    throw new InvalidDataException("External CSS references are not allowed in custom SVG icons.");
            }

            if (element.Name.LocalName.Equals("style", StringComparison.OrdinalIgnoreCase) &&
                ContainsExternalCssReference(element.Value))
                throw new InvalidDataException("External CSS references are not allowed in custom SVG icons.");
        }

        using var safeSvg = new MemoryStream();
        document.Save(safeSvg, SaveOptions.DisableFormatting);
        safeSvg.Position = 0;

        using var svg = new SKSvg();
        var picture = svg.Load(safeSvg);
        if (picture is null)
            throw new InvalidDataException("SVG could not be rendered.");

        var bounds = picture.CullRect;
        if (!float.IsFinite(bounds.Width) || !float.IsFinite(bounds.Height) || bounds.Width <= 0 || bounds.Height <= 0)
            throw new InvalidDataException("SVG has invalid drawing bounds.");

        const int outputSize = 128;
        const float margin = 4;
        var scale = Math.Min((outputSize - margin * 2) / bounds.Width, (outputSize - margin * 2) / bounds.Height);
        if (!float.IsFinite(scale) || scale <= 0)
            throw new InvalidDataException("SVG could not be scaled to an icon.");

        var bitmap = new SKBitmap(new SKImageInfo(outputSize, outputSize, SKColorType.Rgba8888, SKAlphaType.Premul));
        try
        {
            using var canvas = new SKCanvas(bitmap);
            canvas.Clear(SKColors.Transparent);
            var x = (outputSize - bounds.Width * scale) / 2f;
            var y = (outputSize - bounds.Height * scale) / 2f;
            canvas.Translate(x, y);
            canvas.Scale(scale);
            canvas.Translate(-bounds.Left, -bounds.Top);
            canvas.DrawPicture(picture);
            canvas.Flush();
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    private static bool ContainsExternalCssReference(string css)
    {
        if (css.Contains("@import", StringComparison.OrdinalIgnoreCase)) return true;

        var index = 0;
        while ((index = css.IndexOf("url(", index, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            var valueStart = index + 4;
            while (valueStart < css.Length && (char.IsWhiteSpace(css[valueStart]) || css[valueStart] is '\'' or '"'))
                valueStart++;
            if (valueStart >= css.Length || css[valueStart] != '#') return true;

            var close = css.IndexOf(')', valueStart + 1);
            if (close < 0) return true;
            index = close + 1;
        }

        return false;
    }
}
