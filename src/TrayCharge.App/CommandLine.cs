using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using TrayCharge.Core.Config;
using TrayCharge.Core.Devices;
using TrayCharge.Core.Tray;

namespace TrayCharge.App;

/// <summary>Command-line options, including the ones that print something and exit without a window.</summary>
internal static class CommandLine
{
    private const string Help = """
        TrayCharge: battery levels of your wireless devices in the system tray.

        Usage: TrayCharge [options]

          --minimized            Start in the tray without opening the settings window
          --demo                 Add simulated devices for this run
          --safe-mode            Start with custom icons and window effects turned off
          --list [--json]        Print the detected devices and exit
          --render-samples DIR   Write sample icons of every style to DIR and exit
          --version              Print the version and exit
          --help                 Show this help

        Starting TrayCharge while it is already running opens its settings window.
        """;

    public static string Version =>
        typeof(CommandLine).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "unknown";

    public static bool Has(string[] args, string option) => args.Contains(option, StringComparer.OrdinalIgnoreCase);

    private static readonly string[] Known =
    [
        "--minimized", "--demo", "--safe-mode", "--simulate-crash", "--list", "--json",
        "--render-samples", "--version", "--help", "-h", "/?"
    ];

    /// <summary>Runs a print-and-exit option; null means the app should start normally.</summary>
    public static int? TryRun(string[] args)
    {
        if (Has(args, "--help") || Has(args, "-h") || Has(args, "/?")) return Print(Help);
        if (Has(args, "--version")) return Print(Version);
        if (Has(args, "--list")) return ListDevices(json: Has(args, "--json"), demo: Has(args, "--demo"));

        var render = Array.FindIndex(args, a => a.Equals("--render-samples", StringComparison.OrdinalIgnoreCase));
        if (render < 0)
        {
            // macOS adds an argument of its own (-psn_...) when an app is opened from the Finder.
            var unknown = args.FirstOrDefault(a => !Known.Contains(a, StringComparer.OrdinalIgnoreCase) && !a.StartsWith("-psn", StringComparison.Ordinal));
            return unknown is null ? null : Fail($"Unknown option: {unknown}. Use --help to see the options.");
        }
        if (render + 1 < args.Length) return RenderSamples(args[render + 1]);
        return Fail("--render-samples needs a folder.");
    }

    private static int Fail(string message)
    {
        Print(message);
        return 2;
    }

    private static int Print(string text)
    {
        // A Windows GUI program has no console of its own; borrow the one it was started from.
        if (OperatingSystem.IsWindows() && !Console.IsOutputRedirected && AttachConsole(AttachParentProcess))
            Console.SetOut(new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true });
        Console.WriteLine(text);
        return 0;
    }

    private static int ListDevices(bool json, bool demo)
    {
        var log = new DiagnosticsLog();
        var providers = ProviderCatalog.Create(log);
        if (demo) providers.Add(new SimulatedProvider());

        IReadOnlyList<Device> devices;
        using (var manager = new DeviceManager(providers, log))
        {
            manager.PollAllOnceAsync().GetAwaiter().GetResult();
            devices = manager.GetDevices();
        }

        if (json)
        {
            var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
            {
                WriteIndented = true,
                Converters = { new JsonStringEnumConverter() }
            };
            return Print(JsonSerializer.Serialize(devices.Select(d => new
            {
                d.Id, d.Name, d.Category, d.BatteryPct, d.ChargingState, d.ConnectionType, d.Source
            }), options));
        }

        if (devices.Count == 0) return Print("No battery devices found.");
        var width = devices.Max(d => d.Name.Length);
        return Print(string.Join(Environment.NewLine, devices.Select(d =>
            $"{d.Name.PadRight(width)}  {(d.BatteryPct is { } pct ? $"{pct}%" : "?"),4}  {d.ChargingState,-11}  {d.Category}, {d.ConnectionLabel}")));
    }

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

        var count = 0;
        foreach (var size in new[] { 16, 24, 32 })
        foreach (var layout in Enum.GetValues<GroupLayout>())
        {
            // Only these layouts show the group's own style.
            var perStyle = layout is GroupLayout.Single or GroupLayout.Carousel;
            foreach (var style in perStyle ? Enum.GetValues<IconStyle>() : [IconStyle.SolidBar])
            {
                var group = new TrayGroup { Name = "Sample", Layout = layout, Style = style };
                var name = perStyle ? $"{size}px_{layout}_{style}.png" : $"{size}px_{layout}.png";
                File.WriteAllBytes(Path.Combine(outputDir, name), renderer.RenderPng(group, sampleDevices, appearance, size, darkTaskbar: true));
                count++;
            }
        }
        return Print($"Rendered {count} sample icons to {outputDir}");
    }

    private const int AttachParentProcess = -1;

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachConsole(int processId);
}
