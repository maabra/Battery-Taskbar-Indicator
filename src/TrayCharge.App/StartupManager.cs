using System.Xml.Linq;

namespace TrayCharge.App;

/// <summary>Creates per-user login entries for the current desktop operating system.</summary>
internal static class StartupManager
{
    private const string MacLabel = "com.traycharge.app";

    public static bool IsSupported => OperatingSystem.IsLinux() || OperatingSystem.IsMacOS();

    public static void SetEnabled(bool enabled)
    {
        try
        {
            if (OperatingSystem.IsLinux())
                SetLinuxEnabled(enabled);
            else if (OperatingSystem.IsMacOS())
                SetMacEnabled(enabled);
        }
        catch
        {
            // Startup integration is best-effort and must not interrupt normal app use.
        }
    }

    /// <summary>
    /// Rewrites the login entry when it points at an executable that no longer exists
    /// (app moved, reinstalled elsewhere, or the entry was hand-edited). Healthy
    /// entries are left untouched so dev runs never clobber an installed login entry.
    /// </summary>
    public static void RepairIfStale()
    {
        try
        {
            if (OperatingSystem.IsLinux()) RepairLinux();
            else if (OperatingSystem.IsMacOS()) RepairMac();
        }
        catch
        {
            // Best-effort, same as SetEnabled.
        }
    }

    private static void RepairLinux()
    {
        var path = LinuxEntryPath();
        if (!File.Exists(path)) { SetEnabled(true); return; }
        var exe = ExtractDesktopExec(path);
        if (!string.IsNullOrWhiteSpace(exe) && File.Exists(exe)) return;
        SetEnabled(true);
    }

    private static void RepairMac()
    {
        var path = MacPlistPath();
        if (!File.Exists(path)) { SetEnabled(true); return; }
        try
        {
            var doc = XDocument.Load(path);
            var array = doc.Descendants("key").Where(k => k.Value == "ProgramArguments")
                           .Select(k => k.ElementsAfterSelf("array").FirstOrDefault())
                           .FirstOrDefault();
            var exe = array?.Elements("string").FirstOrDefault()?.Value;
            if (!string.IsNullOrWhiteSpace(exe) && File.Exists(exe)) return;
        }
        catch
        {
            // Unparseable plist: leave it alone rather than guess.
            return;
        }
        SetEnabled(true);
    }

    private static string LinuxEntryPath()
        => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "autostart", "traycharge.desktop");

    private static string MacPlistPath()
        => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Library", "LaunchAgents", $"{MacLabel}.plist");

    private static string? ExtractDesktopExec(string entryPath)
    {
        foreach (var line in File.ReadAllLines(entryPath))
        {
            if (!line.StartsWith("Exec=", StringComparison.Ordinal)) continue;
            var value = line["Exec=".Length..].Trim();
            if (value.StartsWith('"'))
            {
                var end = value.IndexOf('"', 1);
                return end > 1 ? value[1..end] : null;
            }
            var space = value.IndexOf(' ');
            return space > 0 ? value[..space] : value;
        }
        return null;
    }

    private static void SetLinuxEnabled(bool enabled)
    {
        var path = LinuxEntryPath();
        if (!enabled)
        {
            if (File.Exists(path)) File.Delete(path);
            return;
        }

        if (!TryGetLaunch(out var executable, out var arguments)) return;
        arguments.Add("--minimized");

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var entry = string.Join('\n',
            "[Desktop Entry]",
            "Type=Application",
            "Name=TrayCharge",
            $"Exec={QuoteDesktopArgument(executable)} {string.Join(" ", arguments.Select(QuoteDesktopArgument))}",
            "Terminal=false",
            "X-GNOME-Autostart-enabled=true",
            string.Empty);
        File.WriteAllText(path, entry);
    }

    private static void SetMacEnabled(bool enabled)
    {
        var path = MacPlistPath();
        if (!enabled)
        {
            if (File.Exists(path)) File.Delete(path);
            return;
        }

        if (!TryGetLaunch(out var executable, out var arguments)) return;
        arguments.Add("--minimized");

        var programArguments = new XElement("array",
            new[] { executable }.Concat(arguments).Select(argument => new XElement("string", argument)));

        var document = new XDocument(
            new XDeclaration("1.0", "UTF-8", null),
            new XElement("plist", new XAttribute("version", "1.0"),
                new XElement("dict",
                    new XElement("key", "Label"),
                    new XElement("string", MacLabel),
                    new XElement("key", "ProgramArguments"),
                    programArguments,
                    new XElement("key", "RunAtLoad"),
                    new XElement("true"))));

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        document.Save(path);
    }

    /// <summary>How to start this app again; development runs go through the dotnet host.</summary>
    internal static bool TryGetLaunch(out string executable, out List<string> arguments)
    {
        executable = Environment.ProcessPath ?? string.Empty;
        arguments = [];
        if (string.IsNullOrWhiteSpace(executable)) return false;

        if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            var assembly = System.Reflection.Assembly.GetEntryAssembly()?.Location;
            if (string.IsNullOrWhiteSpace(assembly)) return false;
            arguments.Add(assembly);
        }

        return true;
    }

    private static string QuoteDesktopArgument(string value)
        => "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("$", "\\$", StringComparison.Ordinal)
            .Replace("`", "\\`", StringComparison.Ordinal)
            .Replace("%", "%%", StringComparison.Ordinal) + "\"";
}
