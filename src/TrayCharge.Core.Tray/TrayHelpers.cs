using TrayCharge.Core.Devices;

namespace TrayCharge.Core.Tray;

public static class DpiSizes
{
    public static readonly int[] Supported = [16, 20, 24, 32, 48, 64];

    public static int PickForScaling(double scaling)
    {
        var target = 16.0 * Math.Max(1.0, scaling);
        return Supported.OrderBy(s => Math.Abs(s - target)).First();
    }
}

public static class TooltipBuilder
{
    public const int WindowsMaxLength = 127;

    /// <summary>
    /// One line per device. <paramref name="detail"/> can add a short extra such as the time left.
    /// When the text does not fit, the details go first, then whole devices ("+2 more").
    /// </summary>
    public static string Build(IReadOnlyList<Device> devices, string? prefix = null, Func<Device, string?>? detail = null, int maxLength = WindowsMaxLength)
    {
        var text = string.Join("\n", Lines(devices, prefix, detail));
        if (text.Length <= maxLength) return text;

        var lines = Lines(devices, prefix, detail: null);
        text = string.Join("\n", lines);
        for (var kept = lines.Count - 1; text.Length > maxLength && kept > 0; kept--)
            text = string.Join("\n", lines.Take(kept)) + $"\n+{lines.Count - kept} more";
        return text.Length <= maxLength ? text : text[..(maxLength - 1)] + "…";
    }

    private static List<string> Lines(IReadOnlyList<Device> devices, string? prefix, Func<Device, string?>? detail)
    {
        var lines = new List<string>();
        if (!string.IsNullOrWhiteSpace(prefix))
            lines.Add(prefix.Trim());

        foreach (var d in devices)
        {
            if (!d.IsConnected)
            {
                lines.Add($"{d.DisplayName}: offline");
                continue;
            }
            var pct = d.BatteryPct.HasValue ? $"{d.BatteryPct.Value}%" : "?";
            var state = d.ChargingState switch
            {
                ChargingState.Charging => " charging",
                ChargingState.Full => " full",
                _ => ""
            };
            var extra = detail?.Invoke(d);
            lines.Add($"{d.DisplayName} {pct}{state}{(string.IsNullOrEmpty(extra) ? "" : $", {extra}")}");
        }
        return lines;
    }
}
