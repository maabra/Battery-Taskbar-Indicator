using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using TrayCharge.Core.Config;
using TrayCharge.Core.Devices;
using TrayCharge.Core.Safety;
using TrayCharge.Core.Tray;

namespace TrayCharge.App;

/// <summary>Colors and wording shared by the flyout, the settings window and the tray menu.</summary>
internal static class Ui
{
    public static readonly IBrush Border = Brush("#2A2F3A");
    public static readonly IBrush Track = Brush("#2A2F3A");
    public static readonly IBrush Text = Brush("#E5E7EB");
    public static readonly IBrush Muted = Brush("#9CA3AF");
    public static readonly IBrush Faint = Brush("#8B93A1");
    public static readonly IBrush Accent = Brush("#3DA5FF");
    public static readonly IBrush Error = Brush("#FF8A8C");
    public static readonly IBrush Success = Brush("#3DDC84");
    public static readonly FontFamily Mono = new("Consolas,Menlo,DejaVu Sans Mono,Monospace");

    private static readonly IconRenderer Renderer = new();

    public static IBrush Brush(string hex) => new SolidColorBrush(Color.Parse(hex)).ToImmutable();

    public static IBrush StateBrush(Device device, AppearanceConfig appearance)
    {
        // The configured icon opacity is about the tray, not about readable text in windows.
        var c = IconRenderer.ResolveStateColor(device, appearance);
        return new SolidColorBrush(Color.FromRgb(c.Red, c.Green, c.Blue)).ToImmutable();
    }

    public static string LevelText(Device device)
        => !device.IsConnected ? "Offline" : device.BatteryPct is { } pct ? $"{pct}%" : "–";

    /// <summary>One line on connection, charging state and time left.</summary>
    public static string StatusText(Device device, BatteryEstimate? estimate)
    {
        if (!device.IsConnected) return $"Last seen {Ago(device.LastSeen)}";

        var parts = new List<string> { device.ConnectionLabel };
        if (device.BatteryPct is null) parts.Add("level not reported");
        if (device.ChargingState == ChargingState.Charging) parts.Add("charging");
        else if (device.ChargingState == ChargingState.Full) parts.Add("full");
        if (estimate is { } e) parts.Add(BatteryHistory.Format(e));
        return string.Join(" · ", parts);
    }

    public static string Ago(DateTimeOffset time)
    {
        var span = DateTimeOffset.UtcNow - time;
        return span.TotalMinutes < 1 ? "just now"
            : span.TotalHours < 1 ? $"{(int)span.TotalMinutes} min ago"
            : span.TotalDays < 1 ? $"{(int)span.TotalHours} h ago"
            : $"{(int)span.TotalDays} d ago";
    }

    /// <summary>The device's silhouette filled to its level, for lists in windows.</summary>
    public static Control DeviceGlyph(Device device, AppearanceConfig appearance, int size = 24)
    {
        var look = new AppearanceConfig { StateColors = appearance.StateColors };
        var group = new TrayGroup { DeviceIds = [device.Id], Style = IconStyle.SolidBar, UseDeviceIcon = true, ShowPercent = false };
        return IconImage(Renderer.RenderPng(group, [device], look, size * 2, darkTaskbar: true, showPercent: false), size);
    }

    public static Image IconImage(byte[] png, int size)
    {
        using var stream = new MemoryStream(png);
        return new Image { Source = new Bitmap(stream), Width = size, Height = size, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
    }

    public static ProgressBar LevelBar(Device device, AppearanceConfig appearance, double height) => new()
    {
        Minimum = 0,
        Maximum = 100,
        Value = device.IsConnected ? device.BatteryPct ?? 0 : 0,
        Height = height,
        MinHeight = height,
        MinWidth = 0,
        CornerRadius = new CornerRadius(1),
        Foreground = StateBrush(device, appearance),
        Background = Track
    };
}
