namespace TrayCharge.Core.Config;

public sealed class AppPaths
{
    public string RootDir { get; }
    public bool IsPortable { get; }
    public string ConfigPath => Path.Combine(RootDir, "config.json");
    public string ConfigTempPath => Path.Combine(RootDir, "config.json.tmp");
    public string CrashPath => Path.Combine(RootDir, "crash.json");
    public string IconsDir => Path.Combine(RootDir, "icons");
    public string LogsDir => Path.Combine(RootDir, "logs");
    public string ThemesDir => Path.Combine(RootDir, "themes");

    public string BackupPath(int index) => Path.Combine(RootDir, $"config.bak.{index}");

    public AppPaths(string rootDir, bool isPortable)
    {
        RootDir = rootDir;
        IsPortable = isPortable;
    }

    public static AppPaths Resolve(string? baseDirectory = null)
    {
        var exeDir = baseDirectory ?? AppContext.BaseDirectory;
        var portableFlag = Path.Combine(exeDir, "portable");
        if (File.Exists(portableFlag))
        {
            return new AppPaths(Path.Combine(exeDir, "data"), isPortable: true);
        }

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return new AppPaths(Path.Combine(appData, "TrayCharge"), isPortable: false);
    }

    public void EnsureDirectories()
    {
        Directory.CreateDirectory(RootDir);
        Directory.CreateDirectory(IconsDir);
        Directory.CreateDirectory(LogsDir);
        Directory.CreateDirectory(ThemesDir);
    }
}
