using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using TrayCharge.Core.Config;
using TrayCharge.Core.Devices;
using TrayCharge.Core.Safety;

namespace TrayCharge.App;

internal static class Program
{
    public static AppPaths Paths { get; private set; } = null!;
    public static DiagnosticsLog Log { get; private set; } = null!;
    public static CrashGuard Guard { get; private set; } = null!;
    public static SingleInstance Instance { get; private set; } = null!;
    public static bool ForceDemo { get; private set; }
    public static bool StartMinimized { get; private set; }

    /// <summary>Set by the app before it shuts down; the new process starts once this one has let go of everything.</summary>
    public static bool RestartRequested { get; set; }

    [STAThread]
    public static int Main(string[] args)
    {
        if (CommandLine.TryRun(args) is { } exitCode) return exitCode;

        if (OperatingSystem.IsLinux() && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
        {
            Console.Error.WriteLine("TrayCharge needs a desktop session (DISPLAY is not set). Use --list to print the batteries here.");
            return 1;
        }

        ForceDemo = CommandLine.Has(args, "--demo");
        StartMinimized = CommandLine.Has(args, "--minimized");
        var forceSafeMode = CommandLine.Has(args, "--safe-mode");

        Paths = AppPaths.Resolve();
        Paths.EnsureDirectories();
        Log = new DiagnosticsLog(500, Path.Combine(Paths.LogsDir, "app.log"));
        CrashGuard.HookGlobalExceptions((src, ex) => Log.Error(src, ex.ToString()));

        // Decide about a second instance before counting the start: opening the app a few times
        // in a row while it runs must not look like a crash loop.
        if (SingleInstance.TryAcquire(Log) is not { } instance)
        {
            var shown = !StartMinimized && SingleInstance.SignalShowSettings();
            Log.Info("Startup", shown ? "Already running; asked it to show the settings." : "Already running; exiting.");
            return 0;
        }

        Instance = instance;
        Guard = new CrashGuard(Paths.CrashPath);
        if (Guard.RecordStart(forceSafeMode))
            Log.Warn("CrashGuard", $"Safe Mode activated (recent unclean starts: {Guard.RecentStartCount}, forced: {forceSafeMode}).");

        if (CommandLine.Has(args, "--simulate-crash"))
        {
            Log.Warn("CrashGuard", "Simulating crash via --simulate-crash (leaving unclean exit marker).");
            Environment.Exit(1);
        }

        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
            Guard.MarkCleanExit();
            Log.Info("Shutdown", "Clean exit.");
        }
        catch (Exception ex)
        {
            Log.Error("Fatal", ex.ToString());
            throw;
        }
        finally
        {
            instance.Dispose();
        }

        if (RestartRequested) StartAgain();
        return 0;
    }

    private static void StartAgain()
    {
        if (!StartupManager.TryGetLaunch(out var executable, out var arguments)) return;
        if (ForceDemo) arguments.Add("--demo");
        try
        {
            Process.Start(new ProcessStartInfo(executable, arguments) { UseShellExecute = false });
        }
        catch (Exception ex)
        {
            Log.Error("Restart", ex.Message);
        }
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
