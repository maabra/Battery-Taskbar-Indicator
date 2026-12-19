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
    /// Works with both fill and stroke paints (the tray uses stroke for the line-art style);
    /// interior detail is cut out with a Clear blend so it stays transparent over any taskbar.
    /// </summary>
    public static void DrawCategoryGlyph(SKCanvas canvas, DeviceCategory category, SKRect bounds, SKPaint paint)
    {
        var b = FitGlyphBounds(category, bounds);
        var w = b.Width;
        var h = b.Height;
        var x = b.Left;
        var y = b.Top;

        using var cut = new SKPaint { Color = SKColors.Transparent, BlendMode = SKBlendMode.Clear, IsAntialias = paint.IsAntialias };

        switch (category)
        {
            case DeviceCategory.Mouse:
                // Tall rounded body, button seam + scroll wheel cut out of the top.
                canvas.DrawRoundRect(x + w * 0.26f, y + h * 0.04f, w * 0.48f, h * 0.92f, w * 0.24f, w * 0.24f, paint);
                canvas.DrawRect(x + w * 0.485f, y + h * 0.04f, w * 0.03f, h * 0.26f, cut);           // L/R button seam
                canvas.DrawRoundRect(x + w * 0.44f, y + h * 0.30f, w * 0.12f, h * 0.18f, w * 0.05f, w * 0.05f, cut); // scroll wheel
                break;

            case DeviceCategory.Keyboard:
                // Wide base with two rows of key cutouts and a spacebar.
                canvas.DrawRoundRect(x + w * 0.03f, y + h * 0.26f, w * 0.94f, h * 0.48f, w * 0.06f, w * 0.06f, paint);
                for (var r = 0; r < 2; r++)
                for (var c = 0; c < 5; c++)
                    canvas.DrawRect(x + w * (0.10f + c * 0.165f), y + h * (0.34f + r * 0.155f), w * 0.11f, h * 0.10f, cut);
                canvas.DrawRect(x + w * 0.30f, y + h * 0.645f, w * 0.40f, h * 0.055f, cut); // spacebar
                break;

            case DeviceCategory.Gamepad:
                // Rounded body with side grips, D-pad cross on the left, action dots on the right.
                canvas.DrawRoundRect(x + w * 0.06f, y + h * 0.28f, w * 0.88f, h * 0.40f, w * 0.16f, w * 0.16f, paint);
                canvas.DrawRoundRect(x + w * 0.08f, y + h * 0.52f, w * 0.24f, h * 0.30f, w * 0.10f, w * 0.10f, paint); // left grip
                canvas.DrawRoundRect(x + w * 0.68f, y + h * 0.52f, w * 0.24f, h * 0.30f, w * 0.10f, w * 0.10f, paint); // right grip
                // D-pad cross (left)
                canvas.DrawRect(x + w * 0.235f, y + h * 0.34f, w * 0.07f, h * 0.24f, cut);
                canvas.DrawRect(x + w * 0.15f, y + h * 0.425f, w * 0.24f, h * 0.07f, cut);
                // Action dots (right)
                canvas.DrawOval(new SKRect(x + w * 0.70f, y + h * 0.36f, x + w * 0.78f, y + h * 0.44f), cut);
                canvas.DrawOval(new SKRect(x + w * 0.82f, y + h * 0.48f, x + w * 0.90f, y + h * 0.56f), cut);
                break;

            case DeviceCategory.Headset:
                // Headband arc over two ear cups, plus a mic boom on the left cup.
                using (var arcPaint = new SKPaint
                {
                    Color = paint.Color, Style = SKPaintStyle.Stroke,
                    StrokeWidth = Math.Max(1.5f, w * 0.11f), IsAntialias = paint.IsAntialias
                })
                {
                    canvas.DrawArc(new SKRect(x + w * 0.16f, y + h * 0.08f, x + w * 0.84f, y + h * 0.76f), 180, 180, false, arcPaint);
                }
                canvas.DrawRoundRect(x + w * 0.10f, y + h * 0.44f, w * 0.22f, h * 0.38f, w * 0.07f, w * 0.07f, paint);
                canvas.DrawRoundRect(x + w * 0.68f, y + h * 0.44f, w * 0.22f, h * 0.38f, w * 0.07f, w * 0.07f, paint);
                // Mic boom
                using (var boom = new SKPaint
                {
                    Color = paint.Color, Style = SKPaintStyle.Stroke,
                    StrokeWidth = Math.Max(1.2f, w * 0.07f), StrokeCap = SKStrokeCap.Round, IsAntialias = paint.IsAntialias
                })
                {
                    canvas.DrawLine(x + w * 0.20f, y + h * 0.80f, x + w * 0.46f, y + h * 0.92f, boom);
                }
                canvas.DrawOval(new SKRect(x + w * 0.42f, y + h * 0.86f, x + w * 0.54f, y + h * 0.98f), paint);
                break;

            case DeviceCategory.EarbudLeft:
            case DeviceCategory.EarbudRight:
                // Bud on top with the stem angled outward (mirrored for the right bud).
                var dir = category == DeviceCategory.EarbudRight ? 1f : -1f;
                canvas.DrawOval(new SKRect(x + w * 0.30f, y + h * 0.10f, x + w * 0.70f, y + h * 0.50f), paint);
                using (var stem = new SKPath())
                {
                    stem.MoveTo(x + w * (0.50f + dir * 0.02f), y + h * 0.44f);
                    stem.LineTo(x + w * (0.50f + dir * 0.16f), y + h * 0.86f);
                    stem.LineTo(x + w * (0.34f + dir * 0.16f), y + h * 0.92f);
                    stem.LineTo(x + w * (0.34f - dir * 0.02f), y + h * 0.50f);
                    stem.Close();
                    canvas.DrawPath(stem, paint);
                }
                break;

            case DeviceCategory.Case:
                // Rounded charging case with lid seam and an LED indicator cutout.
                canvas.DrawRoundRect(x + w * 0.12f, y + h * 0.18f, w * 0.76f, h * 0.64f, w * 0.20f, w * 0.20f, paint);
                canvas.DrawRect(x + w * 0.12f, y + h * 0.46f, w * 0.76f, Math.Max(1f, h * 0.05f), cut); // lid seam
                canvas.DrawOval(new SKRect(x + w * 0.45f, y + h * 0.28f, x + w * 0.55f, y + h * 0.38f), cut); // LED
                break;

            case DeviceCategory.Laptop:
                // Open lid + deck, with a screen cutout so it reads as a display.
                canvas.DrawRoundRect(x + w * 0.14f, y + h * 0.14f, w * 0.72f, h * 0.52f, w * 0.05f, w * 0.05f, paint);
                canvas.DrawRect(x + w * 0.20f, y + h * 0.20f, w * 0.60f, h * 0.40f, cut);
                canvas.DrawRoundRect(x + w * 0.04f, y + h * 0.70f, w * 0.92f, h * 0.14f, w * 0.04f, w * 0.04f, paint);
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
                canvas.DrawRoundRect(x + w * 0.24f, y + h * 0.20f, w * 0.52f, h * 0.68f, w * 0.08f, w * 0.08f, paint);
                canvas.DrawRect(x + w * 0.38f, y + h * 0.10f, w * 0.24f, h * 0.10f, paint);
                break;
        }
    }

    /// <summary>
    /// Centers the glyph in a per-category aspect box inside <paramref name="bounds"/> so a tall
    /// mouse isn't squashed by a wide, short bar area (and vice-versa for keyboards/pads).
    /// </summary>
    private static SKRect FitGlyphBounds(DeviceCategory category, SKRect bounds)
    {
        // Maximum width:height ratio the glyph is drawn at.
        var maxRatio = category switch
        {
            DeviceCategory.Mouse => 0.62f,     // tall
            DeviceCategory.EarbudLeft => 0.62f,
            DeviceCategory.EarbudRight => 0.62f,
            DeviceCategory.Stylus => 0.90f,
            DeviceCategory.Headset => 0.95f,
            DeviceCategory.Gamepad => 1.55f,   // wide
            DeviceCategory.Keyboard => 2.10f,  // widest
            DeviceCategory.Case => 1.45f,
            DeviceCategory.Laptop => 1.70f,
            _ => 1.10f
        };

        var w = bounds.Width;
        var h = bounds.Height;
        if (w <= 0 || h <= 0) return bounds;

        var ratio = w / h;
        if (ratio > maxRatio)
        {
            // Area is wider than the glyph wants: center a narrower column.
            var nw = h * maxRatio;
            var nx = bounds.Left + (w - nw) / 2f;
            return new SKRect(nx, bounds.Top, nx + nw, bounds.Bottom);
        }
        if (ratio < maxRatio * 0.55f)
        {
            // Area is taller than the glyph wants: center a shorter row.
            var nh = w / maxRatio;
            var ny = bounds.Top + (h - nh) / 2f;
            return new SKRect(bounds.Left, ny, bounds.Right, ny + nh);
        }
        return bounds;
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
