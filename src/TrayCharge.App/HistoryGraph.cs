using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using TrayCharge.Core.Devices;
using TrayCharge.Core.Safety;

namespace TrayCharge.App;

/// <summary>
/// Battery level over the last day. The line breaks where the device was away, and stretches
/// spent charging are drawn in the accent color.
/// </summary>
internal sealed class HistoryGraph : Control
{
    private const double LeftMargin = 34;
    private const double BottomMargin = 18;
    private const double TopMargin = 6;

    private static readonly IPen Grid = new Pen(Ui.Border, 1).ToImmutable();
    private static readonly IPen Discharging = new Pen(Ui.Text, 1.75, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round).ToImmutable();
    private static readonly IPen Charging = new Pen(Ui.Accent, 2.25, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round).ToImmutable();

    private readonly IReadOnlyList<BatterySample> _samples;
    private readonly TimeSpan _window;
    private readonly DateTimeOffset _end = DateTimeOffset.UtcNow;

    public HistoryGraph(IReadOnlyList<BatterySample> samples, TimeSpan window)
    {
        _samples = samples;
        _window = window;
        Height = 110;
        ClipToBounds = true;
        if (samples.Count > 0)
        {
            Avalonia.Automation.AutomationProperties.SetName(this,
                $"Battery level over the last {window.TotalHours:0} hours, from {samples[0].Pct}% to {samples[^1].Pct}%");
        }
    }

    public override void Render(DrawingContext context)
    {
        var plot = new Rect(LeftMargin, TopMargin, Math.Max(1, Bounds.Width - LeftMargin - 2), Math.Max(1, Bounds.Height - TopMargin - BottomMargin));
        foreach (var pct in new[] { 0, 50, 100 })
        {
            var y = Math.Round(Y(plot, pct)) + 0.5;
            context.DrawLine(Grid, new Point(plot.Left, y), new Point(plot.Right, y));
            var label = Label($"{pct}%");
            context.DrawText(label, new Point(plot.Left - 6 - label.Width, y - label.Height / 2));
        }

        context.DrawText(Label($"{_window.TotalHours:0} h ago"), new Point(plot.Left, plot.Bottom + 3));
        var now = Label("now");
        context.DrawText(now, new Point(plot.Right - now.Width, plot.Bottom + 3));

        for (var i = 0; i < _samples.Count; i++)
        {
            var sample = _samples[i];
            var from = At(plot, sample.Time, sample.Pct);
            // The level held until the next reading, or until the device went away.
            var last = i == _samples.Count - 1;
            var next = last ? _end : _samples[i + 1].Time;
            if (next - sample.Time > BatteryHistory.MaxGap)
            {
                context.DrawEllipse(Ui.Text, null, from, 1.5, 1.5);
                continue;
            }
            var to = last ? At(plot, _end, sample.Pct) : At(plot, next, _samples[i + 1].Pct);
            context.DrawLine(sample.State == ChargingState.Charging ? Charging : Discharging, from, to);
        }
    }

    private Point At(Rect plot, DateTimeOffset time, int pct)
        => new(plot.Left + plot.Width * Math.Clamp(1 - (_end - time) / _window, 0, 1), Y(plot, pct));

    private static double Y(Rect plot, int pct) => plot.Bottom - plot.Height * pct / 100.0;

    private static FormattedText Label(string text)
        => new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, 10, Ui.Muted);
}
