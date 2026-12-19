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

    private static void SetLinuxEnabled(bool enabled)
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "autostart", "traycharge.desktop");
        if (!enabled)
        {
            if (File.Exists(path)) File.Delete(path);
            return;
        }

        if (!TryGetLaunch(out var executable, out var arguments)) return;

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
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Library", "LaunchAgents", $"{MacLabel}.plist");
        if (!enabled)
        {
            if (File.Exists(path)) File.Delete(path);
            return;
        }

        if (!TryGetLaunch(out var executable, out var arguments)) return;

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

    private static bool TryGetLaunch(out string executable, out string[] arguments)
    {
        executable = Environment.ProcessPath ?? string.Empty;
        arguments = ["--minimized"];
        if (string.IsNullOrWhiteSpace(executable)) return false;

        if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            var assembly = System.Reflection.Assembly.GetEntryAssembly()?.Location;
            if (string.IsNullOrWhiteSpace(assembly)) return false;
            arguments = [assembly, "--minimized"];
        }

        return true;
    }

    private static string QuoteDesktopArgument(string value)
        => "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("$", "\\$", StringComparison.Ordinal)
            .Replace("`", "\\`", StringComparison.Ordinal) + "\"";
}
