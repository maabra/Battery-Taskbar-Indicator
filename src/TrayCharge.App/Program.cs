using Avalonia;
using Avalonia.Controls;
using TrayCharge.Core.Config;
using TrayCharge.Core.Devices;
using TrayCharge.Core.Safety;
using TrayCharge.Core.Tray;

namespace TrayCharge.App;

internal static class Program
{
    public static AppPaths Paths { get; private set; } = null!;
    public static DiagnosticsLog Log { get; private set; } = null!;
    public static CrashGuard Guard { get; private set; } = null!;
    public static bool ForceDemo { get; private set; }
    public static bool StartMinimized { get; private set; }
    public static bool ForceSafeMode { get; private set; }
    public static bool SimulateCrash { get; private set; }

    [STAThread]
    public static int Main(string[] args)
    {
        // Headless sample rendering mode (no Avalonia windowing needed)
        var renderIdx = Array.IndexOf(args, "--render-samples");
        if (renderIdx >= 0 && renderIdx + 1 < args.Length)
        {
            return RenderSamples(args[renderIdx + 1]);
        }

        ForceDemo = args.Contains("--demo", StringComparer.OrdinalIgnoreCase);
        StartMinimized = args.Contains("--minimized", StringComparer.OrdinalIgnoreCase);
        ForceSafeMode = args.Contains("--safe-mode", StringComparer.OrdinalIgnoreCase);
        SimulateCrash = args.Contains("--simulate-crash", StringComparer.OrdinalIgnoreCase);

        Paths = AppPaths.Resolve();
        Paths.EnsureDirectories();
        Log = new DiagnosticsLog(500, Path.Combine(Paths.LogsDir, "app.log"));
        CrashGuard.HookGlobalExceptions((src, ex) => Log.Error(src, ex.ToString()));

        Guard = new CrashGuard(Paths.CrashPath);
        var isSafeMode = Guard.RecordStart(ForceSafeMode);
        if (isSafeMode)
            Log.Warn("CrashGuard", $"Safe Mode activated (recent unclean starts: {Guard.RecentStartCount}, forced: {ForceSafeMode}).");

        if (SimulateCrash)
        {
            Log.Warn("CrashGuard", "Simulating crash via --simulate-crash (leaving unclean exit marker).");
            Environment.Exit(1);
            return 1;
        }

        using var mutex = new Mutex(true, "TrayCharge.SingleInstance", out var isFirst);
        if (!isFirst)
        {
            Log.Info("Startup", "Another instance is already running; exiting.");
            return 0;
        }

        try
        {
            BuildAvaloniaApp()
                .StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
            Guard.MarkCleanExit();
            Log.Info("Shutdown", "Clean exit.");
            return 0;
        }
        catch (Exception ex)
        {
            Log.Error("Fatal", ex.ToString());
            throw;
        }
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    private static int RenderSamples(string outputDir)
    {
        Directory.CreateDirectory(outputDir);
        var renderer = new IconRenderer();
        var appearance = new AppearanceConfig();
        Device[] sampleDevices =
        [
            new() { Id = "s1", Name = "Mouse", Category = DeviceCategory.Mouse, BatteryPct = 92, ChargingState = ChargingState.Full },
            new() { Id = "s2", Name = "Keyboard", Category = DeviceCategory.Keyboard, BatteryPct = 58, ChargingState = ChargingState.Discharging },
            new() { Id = "s3", Name = "Gamepad", Category = DeviceCategory.Gamepad, BatteryPct = 18, ChargingState = ChargingState.Discharging },
            new() { Id = "s4", Name = "Headset", Category = DeviceCategory.Headset, BatteryPct = 76, ChargingState = ChargingState.Charging },
        ];

        int[] sizes = [16, 24, 32];
        var count = 0;

        foreach (var size in sizes)
        foreach (var layout in Enum.GetValues<GroupLayout>())
        {
            if (layout is GroupLayout.Single or GroupLayout.Carousel)
            {
                foreach (var style in Enum.GetValues<IconStyle>())
                {
                    var grp = new TrayGroup { Name = "Sample", Layout = layout, Style = style };
                    var png = renderer.RenderPng(grp, sampleDevices, appearance, size, darkTaskbar: true);
                    File.WriteAllBytes(Path.Combine(outputDir, $"{size}px_{layout}_{style}.png"), png);
                    count++;
                }
            }
            else
            {
                var grp = new TrayGroup { Name = "Sample", Layout = layout, Style = IconStyle.SolidBar };
                var png = renderer.RenderPng(grp, sampleDevices, appearance, size, darkTaskbar: true);
                File.WriteAllBytes(Path.Combine(outputDir, $"{size}px_{layout}.png"), png);
                count++;
            }
        }

        Console.WriteLine($"Rendered {count} sample icons to {outputDir}");
        return 0;
    }
}
