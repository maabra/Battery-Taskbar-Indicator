using SkiaSharp;
using TrayCharge.Core.Config;
using TrayCharge.Core.Devices;

namespace TrayCharge.Core.Tray;

public sealed class IconRenderer
{
    // The bands of the state colors. They describe the level, so they don't move with the alert settings.
    private const int FullFromPct = 85;
    private const int LowUpToPct = 25;
    private const int CriticalUpToPct = 10;

    /// <summary>True when an icon with this look has room for the number, so that hiding it changes something.</summary>
    public static bool ShowsNumber(GroupLayout layout, IconStyle style)
        => layout is GroupLayout.Single or GroupLayout.Carousel &&
           style is IconStyle.Numeric or IconStyle.Badge or IconStyle.SilhouetteNumeric or IconStyle.TaskbarMinimal;

    public byte[] RenderPng(
        TrayGroup group,
        IReadOnlyList<Device> devices,
        AppearanceConfig a,
        int sizePx,
        bool darkTaskbar = true,
        int carouselIndex = 0,
        SKBitmap? customIcon = null,
        double pulsePhase = 0.0,
        bool showPercent = true)
    {
        using var bmp = Render(group, devices, a, sizePx, darkTaskbar, carouselIndex, customIcon, pulsePhase, showPercent);
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    public SKBitmap Render(
        TrayGroup group,
        IReadOnlyList<Device> devices,
        AppearanceConfig a,
        int sizePx,
        bool darkTaskbar = true,
        int carouselIndex = 0,
        SKBitmap? customIcon = null,
        double pulsePhase = 0.0,
        bool showPercent = true)
    {
        sizePx = Math.Clamp(sizePx, 12, 256);
        var info = new SKImageInfo(sizePx, sizePx, SKColorType.Rgba8888, SKAlphaType.Premul);
        var bmp = new SKBitmap(info);
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(SKColors.Transparent);

        var aa = sizePx >= 24 && !a.PixelSnap;
        var pad = Math.Clamp(a.Padding, 0, Math.Max(0, sizePx / 4));
        var rect = new SKRect(pad + a.OffsetX, pad, sizePx - pad + a.OffsetX, sizePx - pad);
        if (rect.Width < 4) rect = new SKRect(0, 0, sizePx, sizePx);

        var trackColor = darkTaskbar
            ? new SKColor(255, 255, 255, 58)
            : new SKColor(0, 0, 0, 58);
        var fgColor = darkTaskbar ? SKColors.White : new SKColor(20, 22, 26);

        if (devices.Count == 0)
        {
            var unknownCol = ParseColor(a.StateColors.Unknown, new SKColor(156, 163, 175));
            DrawEmptyPlaceholder(canvas, rect, unknownCol, trackColor, a, aa);
            return bmp;
        }

        // Apply custom icon if provided in Single mode
        if (customIcon is not null && (group.Layout == GroupLayout.Single || devices.Count == 1))
        {
            var iconRect = new SKRect(rect.Left, rect.Top, rect.Right, rect.Top + rect.Height * 0.72f);
            using var iconPaint = new SKPaint { FilterQuality = SKFilterQuality.High };
            canvas.DrawBitmap(customIcon, iconRect, iconPaint);
            var barRect = new SKRect(rect.Left, rect.Bottom - Math.Max(3f, rect.Height * 0.22f), rect.Right, rect.Bottom);
            DrawHorizontalBar(canvas, barRect, devices[0], a, trackColor, aa, pulsePhase);
            return bmp;
        }

        switch (group.Layout)
        {
            case GroupLayout.Carousel:
                var dev = devices[Math.Abs(carouselIndex) % devices.Count];
                DrawSingleDevice(canvas, rect, dev, group.Style, a, trackColor, fgColor, aa, pulsePhase, showPercent, group.UseDeviceIcon);
                break;

            case GroupLayout.SideBySide:
                DrawSideBySide(canvas, rect, devices, a, trackColor, aa, pulsePhase);
                break;

            case GroupLayout.Stacked:
                DrawStacked(canvas, rect, devices, a, trackColor, aa, pulsePhase);
                break;

            case GroupLayout.Grid2x2:
                DrawGrid2x2(canvas, rect, devices, a, trackColor, aa, pulsePhase);
                break;

            default: // Single
                DrawSingleDevice(canvas, rect, devices[0], group.Style, a, trackColor, fgColor, aa, pulsePhase, showPercent, group.UseDeviceIcon);
                break;
        }

        return bmp;
    }

    private static void DrawSingleDevice(
        SKCanvas canvas, SKRect rect, Device d, IconStyle style,
        AppearanceConfig a, SKColor track, SKColor fg, bool aa, double pulse, bool showPercent = true,
        bool deviceShape = false)
    {
        // Device-shaped variants: swap the battery container for a recognizable category glyph
        // (mouse, keyboard, gamepad, headset, earbud, case, stylus, laptop) while keeping the
        // style's fill treatment. Number tiles (Badge) and the Win11 tray battery keep their
        // own treatment, and the Silhouette* styles are already device-aware.
        if (deviceShape && d.Category != DeviceCategory.Other)
        {
            switch (style)
            {
                case IconStyle.SolidBar:
                case IconStyle.Horizontal:
                    DrawSilhouetteBar(canvas, rect, d, a, track, fg, aa, pulse);
                    return;
                case IconStyle.Vertical:
                    DrawGlyphVertical(canvas, rect, d, a, track, fg, aa, pulse);
                    return;
                case IconStyle.Ring:
                    DrawSilhouetteRing(canvas, rect, d, a, track, fg, aa, pulse);
                    return;
                case IconStyle.Numeric:
                    DrawSilhouetteNumeric(canvas, rect, d, a, fg, aa, pulse, showPercent);
                    return;
            }
        }

        // When the group hides the percentage, text-centric styles fall back to
        // glyph + fill representations instead of rendering an empty tile.
        if (!showPercent)
        {
            switch (style)
            {
                case IconStyle.Numeric:
                case IconStyle.Badge:
                    DrawSilhouetteBar(canvas, rect, d, a, track, fg, aa, pulse);
                    return;
                case IconStyle.SilhouetteNumeric:
                    DrawSilhouetteNumeric(canvas, rect, d, a, fg, aa, pulse, showPercent: false);
                    return;
                case IconStyle.TaskbarMinimal:
                    DrawTaskbarMinimal(canvas, rect, d, a, fg, aa, pulse, showPercent: false);
                    return;
            }
        }

        switch (style)
        {
            case IconStyle.Vertical:
                DrawVerticalBar(canvas, rect, d, a, track, aa, pulse);
                break;
            case IconStyle.Horizontal:
                DrawHorizontalBar(canvas, rect, d, a, track, aa, pulse);
                break;
            case IconStyle.Ring:
                DrawRing(canvas, rect, d, a, track, fg, pulse);
                break;
            case IconStyle.Numeric:
                DrawNumeric(canvas, rect, d, a, fg, pulse);
                break;
            case IconStyle.SilhouetteBar:
                DrawSilhouetteBar(canvas, rect, d, a, track, fg, aa, pulse);
                break;
            case IconStyle.Badge:
                DrawBadge(canvas, rect, d, a, aa, pulse);
                break;
            case IconStyle.SilhouetteNumeric:
                DrawSilhouetteNumeric(canvas, rect, d, a, fg, aa, pulse);
                break;
            case IconStyle.TaskbarMinimal:
                DrawTaskbarMinimal(canvas, rect, d, a, fg, aa, pulse);
                break;
            case IconStyle.Win11:
                DrawWin11(canvas, rect, d, a, fg, aa, pulse);
                break;
            case IconStyle.SilhouetteRing:
                DrawSilhouetteRing(canvas, rect, d, a, track, fg, aa, pulse);
                break;
            default: // SolidBar
                DrawSolidBattery(canvas, rect, d, a, track, aa, pulse);
                break;
        }
    }

    private static void DrawSideBySide(
        SKCanvas canvas, SKRect rect, IReadOnlyList<Device> devices,
        AppearanceConfig a, SKColor track, bool aa, double pulse)
    {
        var count = Math.Min(devices.Count, 4);
        var gap = rect.Width >= 20 ? 2f : 1f;
        var totalGap = gap * (count - 1);
        var barW = (rect.Width - totalGap) / count;
        if (barW < 2f) { gap = 0f; barW = rect.Width / count; }

        for (var i = 0; i < count; i++)
        {
            var x = rect.Left + i * (barW + gap);
            var cell = Snap(new SKRect(x, rect.Top, x + barW, rect.Bottom), a.PixelSnap);
            DrawVerticalBar(canvas, cell, devices[i], a, track, aa, pulse);
        }
    }

    private static void DrawStacked(
        SKCanvas canvas, SKRect rect, IReadOnlyList<Device> devices,
        AppearanceConfig a, SKColor track, bool aa, double pulse)
    {
        var count = Math.Min(devices.Count, 4);
        var gap = rect.Height >= 20 ? 2f : 1f;
        var totalGap = gap * (count - 1);
        var barH = (rect.Height - totalGap) / count;
        if (barH < 2f) { gap = 0f; barH = rect.Height / count; }

        for (var i = 0; i < count; i++)
        {
            var y = rect.Top + i * (barH + gap);
            var cell = Snap(new SKRect(rect.Left, y, rect.Right, y + barH), a.PixelSnap);
            DrawHorizontalBar(canvas, cell, devices[i], a, track, aa, pulse);
        }
    }

    private static void DrawGrid2x2(
        SKCanvas canvas, SKRect rect, IReadOnlyList<Device> devices,
        AppearanceConfig a, SKColor track, bool aa, double pulse)
    {
        var count = Math.Min(devices.Count, 4);
        var gap = rect.Width >= 20 ? 2f : 1f;
        var cellW = (rect.Width - gap) / 2f;
        var cellH = (rect.Height - gap) / 2f;

        for (var i = 0; i < count; i++)
        {
            var col = i % 2;
            var row = i / 2;
            var cx = rect.Left + col * (cellW + gap);
            var cy = rect.Top + row * (cellH + gap);
            var cell = Snap(new SKRect(cx, cy, cx + cellW, cy + cellH), a.PixelSnap);
            DrawHorizontalBar(canvas, cell, devices[i], a, track, aa, pulse);
        }
    }

    private static void DrawSolidBattery(
        SKCanvas canvas, SKRect rect, Device d, AppearanceConfig a, SKColor track, bool aa, double pulse)
    {
        var tipW = Math.Max(1f, MathF.Round(rect.Width * 0.14f));
        var body = Snap(new SKRect(rect.Left, rect.Top + rect.Height * 0.12f, rect.Right - tipW, rect.Bottom - rect.Height * 0.12f), a.PixelSnap);
        var tip = Snap(new SKRect(body.Right, body.MidY - body.Height * 0.25f, rect.Right, body.MidY + body.Height * 0.25f), a.PixelSnap);

        var r = Math.Min(a.CornerRadius, Math.Min(body.Width, body.Height) * 0.3f);
        var color = ResolveStateColor(d, a, pulse);

        using var trackPaint = new SKPaint { Color = track, IsAntialias = aa };
        canvas.DrawRoundRect(body, r, r, trackPaint);
        canvas.DrawRect(tip, trackPaint);

        var pct = Math.Clamp(d.BatteryPct ?? 0, 0, 100) / 100f;
        var inner = body;
        inner.Inflate(-1f, -1f);
        if (inner.Width > 0 && inner.Height > 0 && pct > 0)
        {
            var fillW = Math.Max(1f, inner.Width * pct);
            var fillRect = Snap(new SKRect(inner.Left, inner.Top, inner.Left + fillW, inner.Bottom), a.PixelSnap);
            using var fillPaint = MakeFillPaint(color, a, aa);
            canvas.DrawRoundRect(fillRect, Math.Max(0, r - 1), Math.Max(0, r - 1), fillPaint);
        }

        if (a.StrokeWidth > 0)
        {
            using var strokePaint = new SKPaint
            {
                Color = color.WithAlpha(220),
                Style = SKPaintStyle.Stroke,
                StrokeWidth = Math.Min(1.5f, (float)a.StrokeWidth),
                IsAntialias = aa
            };
            canvas.DrawRoundRect(body, r, r, strokePaint);
        }

        if (d.ChargingState == ChargingState.Charging)
            IconLibrary.DrawBolt(canvas, body, SKColors.White, aa);
    }

    private static void DrawVerticalBar(
        SKCanvas canvas, SKRect rect, Device d, AppearanceConfig a, SKColor track, bool aa, double pulse)
    {
        var r = Math.Min(a.CornerRadius, rect.Width * 0.3f);
        using var trackPaint = new SKPaint { Color = track, IsAntialias = aa };
        canvas.DrawRoundRect(rect, r, r, trackPaint);

        var color = ResolveStateColor(d, a, pulse);
        var pct = d.BatteryPct.HasValue ? Math.Clamp(d.BatteryPct.Value, 0, 100) / 100f : 0.35f;
        var fillH = Math.Max(1f, rect.Height * pct);
        var fill = Snap(new SKRect(rect.Left, rect.Bottom - fillH, rect.Right, rect.Bottom), a.PixelSnap);

        using var fillPaint = MakeFillPaint(color, a, aa);
        canvas.DrawRoundRect(fill, r, r, fillPaint);

        if (a.StrokeWidth > 0 && rect.Width >= 6)
        {
            using var stroke = new SKPaint { Color = SKColors.Black.WithAlpha(90), Style = SKPaintStyle.Stroke, StrokeWidth = 1f, IsAntialias = aa };
            canvas.DrawRoundRect(rect, r, r, stroke);
        }
    }

    private static void DrawHorizontalBar(
        SKCanvas canvas, SKRect rect, Device d, AppearanceConfig a, SKColor track, bool aa, double pulse)
    {
        var r = Math.Min(a.CornerRadius, rect.Height * 0.3f);
        using var trackPaint = new SKPaint { Color = track, IsAntialias = aa };
        canvas.DrawRoundRect(rect, r, r, trackPaint);

        var color = ResolveStateColor(d, a, pulse);
        var pct = d.BatteryPct.HasValue ? Math.Clamp(d.BatteryPct.Value, 0, 100) / 100f : 0.35f;
        var fillW = d.BatteryPct == 0 ? 0f : Math.Max(2f, rect.Width * pct);
        if (fillW > 0f)
        {
            var fill = Snap(new SKRect(rect.Left, rect.Top, Math.Min(rect.Right, rect.Left + fillW), rect.Bottom), a.PixelSnap);
            var fillR = Math.Min(r, fill.Width * 0.3f);
            using var fillPaint = MakeFillPaint(color, a, aa);
            canvas.DrawRoundRect(fill, fillR, fillR, fillPaint);
        }
    }

    private static void DrawRing(
        SKCanvas canvas, SKRect rect, Device d, AppearanceConfig a, SKColor track, SKColor fg, double pulse)
    {
        var strokeW = Math.Max(2f, rect.Width * 0.16f);
        var arcRect = new SKRect(rect.Left + strokeW / 2, rect.Top + strokeW / 2, rect.Right - strokeW / 2, rect.Bottom - strokeW / 2);
        var color = ResolveStateColor(d, a, pulse);

        using var trackPaint = new SKPaint { Color = track, Style = SKPaintStyle.Stroke, StrokeWidth = strokeW, IsAntialias = true };
        canvas.DrawOval(arcRect, trackPaint);

        var sweep = d.BatteryPct.HasValue ? 360f * Math.Clamp(d.BatteryPct.Value, 0, 100) / 100f : 90f;
        using var fillPaint = new SKPaint { Color = color, Style = SKPaintStyle.Stroke, StrokeWidth = strokeW, StrokeCap = SKStrokeCap.Butt, IsAntialias = true };
        canvas.DrawArc(arcRect, -90f, sweep, false, fillPaint);

        if (d.ChargingState == ChargingState.Charging)
        {
            var boltBox = new SKRect(rect.MidX - rect.Width * 0.22f, rect.MidY - rect.Height * 0.24f, rect.MidX + rect.Width * 0.22f, rect.MidY + rect.Height * 0.24f);
            IconLibrary.DrawBolt(canvas, boltBox, fg, true);
        }
    }

    private static void DrawNumeric(
        SKCanvas canvas, SKRect rect, Device d, AppearanceConfig a, SKColor fg, double pulse)
    {
        var text = d.BatteryPct.HasValue ? d.BatteryPct.Value.ToString() : "?";
        var color = ResolveStateColor(d, a, pulse);

        // Subtle bottom accent bar so color state is always readable at a glance
        var barH = Math.Max(2f, rect.Height * 0.16f);
        var bar = Snap(new SKRect(rect.Left, rect.Bottom - barH, rect.Right, rect.Bottom), a.PixelSnap);
        using var barPaint = MakeFillPaint(color, a, false);
        canvas.DrawRect(bar, barPaint);

        var textArea = new SKRect(rect.Left, rect.Top, rect.Right, bar.Top);
        var fontSize = Math.Min((float)a.FontSize, Math.Max(6f, textArea.Height * (text.Length >= 3 ? 0.72f : 0.90f)));
        var fontWeight = (SKFontStyleWeight)Math.Clamp(a.FontWeight, 100, 900);
        using var typeface = SKTypeface.FromFamilyName(a.FontFamily, fontWeight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright)
            ?? SKTypeface.Default;
        using var paint = new SKPaint
        {
            Color = color,
            TextSize = fontSize,
            Typeface = typeface,
            IsAntialias = rect.Width >= 20,
            TextAlign = SKTextAlign.Center
        };

        var bounds = new SKRect();
        paint.MeasureText(text, ref bounds);
        if (bounds.Width > textArea.Width && bounds.Width > 0)
        {
            paint.TextSize *= (textArea.Width / bounds.Width) * 0.96f;
            paint.MeasureText(text, ref bounds);
        }

        var baseline = textArea.MidY - bounds.MidY;
        if (a.PixelSnap) baseline = MathF.Round(baseline);

        // Optional dark outline preserves readability on light and dark taskbars.
        if (a.FontOutlineWidth > 0)
        {
            using var outline = new SKPaint
            {
                Color = SKColors.Black.WithAlpha(180),
                TextSize = paint.TextSize,
                Typeface = typeface,
                IsAntialias = paint.IsAntialias,
                TextAlign = SKTextAlign.Center,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = (float)a.FontOutlineWidth
            };
            canvas.DrawText(text, textArea.MidX, baseline, outline);
        }
        canvas.DrawText(text, textArea.MidX, baseline, paint);
    }

    private static void DrawSilhouetteBar(
        SKCanvas canvas, SKRect rect, Device d, AppearanceConfig a, SKColor track, SKColor fg, bool aa, double pulse)
    {
        var barH = Math.Max(3f, MathF.Round(rect.Height * 0.24f));
        var glyphArea = new SKRect(rect.Left, rect.Top, rect.Right, rect.Bottom - barH - 1f);
        var barArea = new SKRect(rect.Left, rect.Bottom - barH, rect.Right, rect.Bottom);

        using var glyphPaint = new SKPaint
        {
            Color = d.IsConnected ? fg : ParseColor(a.StateColors.Disconnected, fg),
            Style = SKPaintStyle.Fill,
            IsAntialias = aa
        };
        IconLibrary.DrawCategoryGlyph(canvas, d.Category, glyphArea, glyphPaint);
        DrawHorizontalBar(canvas, barArea, d, a, track, aa, pulse);

        if (d.ChargingState == ChargingState.Charging)
            IconLibrary.DrawBolt(canvas, new SKRect(rect.Right - rect.Width * 0.45f, rect.Top, rect.Right, rect.Top + rect.Height * 0.48f), ResolveStateColor(d, a, pulse), aa);
    }

    /// <summary>
    /// Blocky filled tile with the percentage inside, matching the "75" badge references.
    /// Text color auto-flips (white on dark fills, black on light fills) for contrast.
    /// </summary>
    private static void DrawBadge(SKCanvas canvas, SKRect rect, Device d, AppearanceConfig a, bool aa, double pulse)
    {
        var r = Math.Min(a.CornerRadius, Math.Min(rect.Width, rect.Height) * 0.3f);
        var color = ResolveStateColor(d, a, pulse);

        using var fillPaint = MakeFillPaint(color, a, aa);
        canvas.DrawRoundRect(rect, r, r, fillPaint);

        var textColor = IsLight(color) ? SKColors.Black.WithAlpha(230) : SKColors.White.WithAlpha(235);
        var text = d.BatteryPct.HasValue ? d.BatteryPct.Value.ToString() : "?";
        var inset = new SKRect(rect.Left + rect.Width * 0.06f, rect.Top + rect.Height * 0.04f, rect.Right - rect.Width * 0.06f, rect.Bottom - rect.Height * 0.04f);
        DrawFittedText(canvas, text, inset, textColor, a, aa, outlineWidth: 0);

        if (d.ChargingState == ChargingState.Charging)
            IconLibrary.DrawBolt(canvas, new SKRect(rect.Right - rect.Width * 0.42f, rect.Top + rect.Height * 0.06f, rect.Right - rect.Width * 0.04f, rect.Top + rect.Height * 0.52f), SKColors.White, aa);
    }

    /// <summary>
    /// Device-shaped Vertical variant: category glyph on the left with a slim vertical
    /// gauge on the right (the glyph replaces the battery container).
    /// </summary>
    private static void DrawGlyphVertical(
        SKCanvas canvas, SKRect rect, Device d, AppearanceConfig a, SKColor track, SKColor fg, bool aa, double pulse)
    {
        var glyphW = rect.Width * 0.62f;
        var glyphArea = new SKRect(rect.Left, rect.Top, rect.Left + glyphW, rect.Bottom);
        using var glyphPaint = new SKPaint
        {
            Color = d.IsConnected ? fg : ParseColor(a.StateColors.Disconnected, fg),
            Style = SKPaintStyle.Fill,
            IsAntialias = aa
        };
        IconLibrary.DrawCategoryGlyph(canvas, d.Category, glyphArea, glyphPaint);

        var barRect = new SKRect(
            rect.Left + glyphW + Math.Max(1f, rect.Width * 0.06f),
            rect.Top + rect.Height * 0.06f,
            rect.Right,
            rect.Bottom - rect.Height * 0.06f);
        if (barRect.Width >= 2f)
            DrawVerticalBar(canvas, barRect, d, a, track, aa, pulse);

        if (d.ChargingState == ChargingState.Charging)
            IconLibrary.DrawBolt(canvas, new SKRect(rect.Right - rect.Width * 0.4f, rect.Top, rect.Right, rect.Top + rect.Height * 0.4f), ResolveStateColor(d, a, pulse), aa);
    }

    /// <summary>
    /// "One icon per device" look: category silhouette tinted by state above the percentage.
    /// </summary>
    private static void DrawSilhouetteNumeric(SKCanvas canvas, SKRect rect, Device d, AppearanceConfig a, SKColor fg, bool aa, double pulse, bool showPercent = true)
    {
        var color = ResolveStateColor(d, a, pulse);
        var glyphH = showPercent ? rect.Height * 0.58f : rect.Height * 0.94f;
        var glyphArea = new SKRect(rect.Left + rect.Width * 0.08f, rect.Top, rect.Right - rect.Width * 0.08f, rect.Top + glyphH);

        var glyphColor = d.IsConnected ? color : ParseColor(a.StateColors.Disconnected, fg);
        using var glyphPaint = new SKPaint { Color = glyphColor, Style = SKPaintStyle.Fill, IsAntialias = aa };
        IconLibrary.DrawCategoryGlyph(canvas, d.Category, glyphArea, glyphPaint);

        if (!showPercent) return;

        var text = d.BatteryPct.HasValue ? d.BatteryPct.Value.ToString() : "?";
        var textArea = new SKRect(rect.Left, rect.Top + glyphH - rect.Height * 0.04f, rect.Right, rect.Bottom);
        DrawFittedText(canvas, text, textArea, d.IsConnected ? color : ParseColor(a.StateColors.Disconnected, fg), a, aa);
    }

    /// <summary>
    /// Taskbar-hub reference look: monochrome line-art (stroked) device glyph on the
    /// left and the plain percentage text beside it, as in the reference screenshot.
    /// </summary>
    private static void DrawTaskbarMinimal(SKCanvas canvas, SKRect rect, Device d, AppearanceConfig a, SKColor fg, bool aa, double pulse, bool showPercent = true)
    {
        var color = d.IsConnected ? ResolveStateColor(d, a, pulse) : ParseColor(a.StateColors.Disconnected, fg);

        var glyphRight = showPercent ? rect.Left + rect.Height * 0.86f : rect.Right - rect.Width * 0.04f;
        var glyph = new SKRect(
            rect.Left + rect.Width * 0.04f,
            rect.Top + rect.Height * 0.10f,
            glyphRight,
            rect.Bottom - rect.Height * 0.10f);
        using var stroke = new SKPaint
        {
            Color = color,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = Math.Max(1f, rect.Height * 0.055f),
            IsAntialias = aa
        };
        IconLibrary.DrawCategoryGlyph(canvas, d.Category, glyph, stroke);

        if (!showPercent) return;

        var text = d.BatteryPct.HasValue ? d.BatteryPct.Value + "%" : "?";
        var textArea = new SKRect(rect.Left + rect.Height * 0.92f, rect.Top, rect.Right, rect.Bottom);
        DrawFittedText(canvas, text, textArea, color, a, aa);
    }

    /// <summary>
    /// Ring/arc gauge around the category silhouette, matching the dark-taskbar ring reference.
    /// </summary>
    private static void DrawSilhouetteRing(SKCanvas canvas, SKRect rect, Device d, AppearanceConfig a, SKColor track, SKColor fg, bool aa, double pulse)
    {
        var strokeW = Math.Max(2f, rect.Width * 0.16f);
        var arcRect = new SKRect(rect.Left + strokeW / 2, rect.Top + strokeW / 2, rect.Right - strokeW / 2, rect.Bottom - strokeW / 2);
        var color = ResolveStateColor(d, a, pulse);

        using var trackPaint = new SKPaint { Color = track, Style = SKPaintStyle.Stroke, StrokeWidth = strokeW, IsAntialias = true };
        canvas.DrawOval(arcRect, trackPaint);

        var sweep = d.BatteryPct.HasValue ? 360f * Math.Clamp(d.BatteryPct.Value, 0, 100) / 100f : 90f;
        using var fillPaint = new SKPaint { Color = color, Style = SKPaintStyle.Stroke, StrokeWidth = strokeW, StrokeCap = SKStrokeCap.Butt, IsAntialias = true };
        canvas.DrawArc(arcRect, -90f, sweep, false, fillPaint);

        var glyphHalf = rect.Width * 0.26f;
        var glyphArea = new SKRect(rect.MidX - glyphHalf, rect.MidY - glyphHalf, rect.MidX + glyphHalf, rect.MidY + glyphHalf);
        var glyphColor = d.IsConnected ? fg : ParseColor(a.StateColors.Disconnected, fg);
        using var glyphPaint = new SKPaint { Color = glyphColor, Style = SKPaintStyle.Fill, IsAntialias = true };
        IconLibrary.DrawCategoryGlyph(canvas, d.Category, glyphArea, glyphPaint);

        if (d.ChargingState == ChargingState.Charging)
            IconLibrary.DrawBolt(canvas, new SKRect(rect.Right - rect.Width * 0.42f, rect.Bottom - rect.Height * 0.5f, rect.Right - rect.Width * 0.02f, rect.Bottom - rect.Height * 0.06f), color, aa);
    }

    /// <summary>Windows 11 system-tray battery: bold rounded outline with a level-tinted fill,
    /// filled terminal nub, bolt overlay while charging, X when the level is unknown.</summary>
    private static void DrawWin11(SKCanvas canvas, SKRect rect, Device d, AppearanceConfig a, SKColor fg, bool aa, double pulse)
    {
        var gap = Math.Max(1f, rect.Width * 0.045f);
        var tipW = Math.Max(2f, rect.Width * 0.10f);
        var tipH = rect.Height * 0.36f;
        var inset = rect.Height * 0.14f;
        var body = Snap(new SKRect(rect.Left, rect.Top + inset, rect.Right - tipW - gap, rect.Bottom - inset), a.PixelSnap);
        var tip = Snap(new SKRect(body.Right + gap, body.MidY - tipH / 2f, rect.Right, body.MidY + tipH / 2f), a.PixelSnap);
        var r = Math.Min(body.Height * 0.30f, body.Width * 0.22f);
        var stroke = Math.Max(1.6f, body.Height * 0.16f);

        using var outlinePaint = new SKPaint { Color = fg, Style = SKPaintStyle.Stroke, StrokeWidth = stroke, IsAntialias = aa };
        canvas.DrawRoundRect(body, r, r, outlinePaint);
        using var tipPaint = new SKPaint { Color = fg, IsAntialias = aa };
        canvas.DrawRoundRect(tip, tipH * 0.35f, tipH * 0.35f, tipPaint);

        if (d.BatteryPct is null || !d.IsConnected)
        {
            var m = body;
            m.Inflate(-stroke - body.Height * 0.18f, -stroke - body.Height * 0.18f);
            using var xp = new SKPaint { Color = fg, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(1.6f, stroke * 0.9f), StrokeCap = SKStrokeCap.Round, IsAntialias = aa };
            canvas.DrawLine(m.Left, m.Top, m.Right, m.Bottom, xp);
            canvas.DrawLine(m.Left, m.Bottom, m.Right, m.Top, xp);
            return;
        }

        var inner = body;
        inner.Inflate(-stroke * 0.5f - 1f, -stroke * 0.5f - 1f);
        var pct = Math.Clamp(d.BatteryPct.Value, 0, 100) / 100f;
        if (pct > 0 && inner.Width > 1f)
        {
            var fillW = Math.Max(stroke, inner.Width * pct);
            var fill = Snap(new SKRect(inner.Left, inner.Top, inner.Left + fillW, inner.Bottom), a.PixelSnap);
            var color = ResolveStateColor(d, a, pulse);
            using var fillPaint = MakeFillPaint(color, a, aa);
            canvas.DrawRoundRect(fill, Math.Max(0f, r - stroke * 0.5f), Math.Max(0f, r - stroke * 0.5f), fillPaint);
        }

        if (d.ChargingState == ChargingState.Charging)
            IconLibrary.DrawBolt(canvas, body, fg, aa);
    }

    /// <summary>
    /// Draws <paramref name="text"/> centered in <paramref name="area"/>, shrinking the font until it fits.
    /// <paramref name="outlineWidth"/> overrides the global font outline (0 disables it), useful for
    /// text drawn on top of solid fills where an outline would hurt legibility.
    /// </summary>
    private static void DrawFittedText(SKCanvas canvas, string text, SKRect area, SKColor color, AppearanceConfig a, bool aa, double outlineWidth = -1, SKColor? outlineColor = null)
    {
        var fontWeight = (SKFontStyleWeight)Math.Clamp(a.FontWeight, 100, 900);
        using var typeface = SKTypeface.FromFamilyName(a.FontFamily, fontWeight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright) ?? SKTypeface.Default;
        using var paint = new SKPaint
        {
            Color = color,
            TextSize = Math.Max(5f, Math.Min((float)a.FontSize, area.Height)),
            Typeface = typeface,
            IsAntialias = aa,
            TextAlign = SKTextAlign.Center
        };

        var bounds = new SKRect();
        paint.MeasureText(text, ref bounds);
        var maxW = Math.Max(2f, area.Width);
        var maxH = Math.Max(2f, area.Height * (text.Length >= 3 ? 0.85f : 1.0f));
        if (bounds.Width > maxW || bounds.Height > maxH)
        {
            var scale = Math.Min(maxW / Math.Max(bounds.Width, 0.01f), maxH / Math.Max(bounds.Height, 0.01f));
            paint.TextSize = Math.Max(4f, paint.TextSize * scale * 0.98f);
            paint.MeasureText(text, ref bounds);
        }

        var baseline = area.MidY - bounds.MidY;
        if (a.PixelSnap) baseline = MathF.Round(baseline);

        var ow = outlineWidth < 0 ? a.FontOutlineWidth : outlineWidth;
        if (ow > 0)
        {
            using var outline = new SKPaint
            {
                Color = outlineColor ?? SKColors.Black.WithAlpha(180),
                TextSize = paint.TextSize,
                Typeface = typeface,
                IsAntialias = paint.IsAntialias,
                TextAlign = SKTextAlign.Center,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = (float)ow
            };
            canvas.DrawText(text, area.MidX, baseline, outline);
        }
        canvas.DrawText(text, area.MidX, baseline, paint);
    }

    /// <summary>Approximate relative-luminance check used to pick contrasting badge text.</summary>
    private static bool IsLight(SKColor c)
        => (0.2126f * c.Red + 0.7152f * c.Green + 0.0722f * c.Blue) > 150f;

    /// <summary>
    /// Continuous red→orange→yellow→lime→green level ramp (sampled from the reference battery-color ramp).
    /// </summary>
    private static SKColor RampColor(int pct, AppearanceConfig a)
    {
        SKColor[] stops =
        [
            ParseColor(a.StateColors.RampRed, new SKColor(0xF0, 0x1D, 0x26)),
            ParseColor(a.StateColors.RampOrange, new SKColor(0xF6, 0x7D, 0x20)),
            ParseColor(a.StateColors.RampYellow, new SKColor(0xFA, 0xB0, 0x43)),
            ParseColor(a.StateColors.RampLime, new SKColor(0xA9, 0xCF, 0x3C)),
            ParseColor(a.StateColors.RampGreen, new SKColor(0x3A, 0xB3, 0x49)),
        ];
        var p = Math.Clamp(pct, 0, 100);
        var segment = Math.Min(3, p / 25);
        var t = (p - segment * 25) / 25f;
        var c0 = stops[segment];
        var c1 = stops[segment + 1];
        return new SKColor(
            (byte)Math.Round(c0.Red + (c1.Red - c0.Red) * t),
            (byte)Math.Round(c0.Green + (c1.Green - c0.Green) * t),
            (byte)Math.Round(c0.Blue + (c1.Blue - c0.Blue) * t),
            c0.Alpha);
    }

    private static void DrawEmptyPlaceholder(SKCanvas canvas, SKRect rect, SKColor color, SKColor track, AppearanceConfig a, bool aa)
    {
        using var paint = new SKPaint { Color = track, IsAntialias = aa };
        canvas.DrawRoundRect(rect, a.CornerRadius, a.CornerRadius, paint);
        using var dot = new SKPaint { Color = color, IsAntialias = aa };
        canvas.DrawCircle(rect.MidX, rect.MidY, Math.Max(1.5f, rect.Width * 0.14f), dot);
    }

    public static SKColor ResolveStateColor(Device d, AppearanceConfig a, double pulsePhase = 0.0)
    {
        SKColor c;
        if (!d.IsConnected)
            c = ParseColor(a.StateColors.Disconnected, new SKColor(107, 114, 128));
        else if (!d.BatteryPct.HasValue)
            c = ParseColor(a.StateColors.Unknown, new SKColor(156, 163, 175));
        else if (d.ChargingState == ChargingState.Charging)
            c = ParseColor(a.StateColors.Charging, new SKColor(0, 229, 255));
        else if (a.StateColors.UseLevelRamp)
            c = RampColor(d.BatteryPct.Value, a);
        else if (d.ChargingState == ChargingState.Full || d.BatteryPct.Value >= FullFromPct)
            c = ParseColor(a.StateColors.Full, new SKColor(61, 220, 132));
        else if (d.BatteryPct.Value <= CriticalUpToPct)
            c = ParseColor(a.StateColors.Critical, new SKColor(255, 77, 79));
        else if (d.BatteryPct.Value <= LowUpToPct)
            c = ParseColor(a.StateColors.Low, new SKColor(255, 176, 32));
        else
            c = ParseColor(a.StateColors.Normal, new SKColor(61, 165, 255));

        var alpha = (byte)Math.Clamp((int)(a.StateOpacity * 255), 25, 255);
        if (d.ChargingState == ChargingState.Charging && a.AnimateCharging && pulsePhase > 0)
        {
            var factor = 0.65 + 0.35 * Math.Sin(pulsePhase * Math.PI * 2);
            alpha = (byte)Math.Clamp((int)(alpha * factor), 80, 255);
        }

        return c.WithAlpha(alpha);
    }

    private static SKPaint MakeFillPaint(SKColor color, AppearanceConfig a, bool aa)
    {
        var paint = new SKPaint { Color = color, Style = SKPaintStyle.Fill, IsAntialias = aa };
        if (a.GlowStrength > 0.05)
        {
            paint.MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Solid, (float)(a.GlowStrength * 2.5));
        }
        return paint;
    }

    private static SKRect Snap(SKRect r, bool snap)
        => snap ? new SKRect(MathF.Round(r.Left), MathF.Round(r.Top), MathF.Round(r.Right), MathF.Round(r.Bottom)) : r;

    public static SKColor ParseColor(string? hex, SKColor fallback)
    {
        if (!string.IsNullOrWhiteSpace(hex) && SKColor.TryParse(hex.Trim(), out var parsed))
            return parsed;
        return fallback;
    }
}
