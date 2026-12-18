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

    public static string Build(IReadOnlyList<Device> devices, string? prefix = null)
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
            lines.Add($"{d.DisplayName} {pct}{state}");
        }

        var text = string.Join("\n", lines);
        if (text.Length > WindowsMaxLength)
            text = text[..(WindowsMaxLength - 1)] + "…";
        return text;
    }
}
