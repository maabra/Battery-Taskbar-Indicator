using System.Diagnostics;

namespace TrayCharge.Core.Devices;

/// <summary>
/// Detects whether the foreground window on Linux is fullscreen (or maximized) using the
/// EWMH _NET_ACTIVE_WINDOW / _NET_WM_STATE properties via the <c>xprop</c> utility.
/// </summary>
/// <remarks>
/// <para>
/// This works on X11 sessions and on XWayland windows when <c>DISPLAY</c> is exported.
/// Pure Wayland sessions have no standardized active-window/fullscreen protocol, so the
/// probe reports <c>null</c> ("unknown") there and callers should keep their last known
/// state instead of treating unknown as "not fullscreen".
/// </para>
/// <para>
/// All parsing lives in pure static methods so it can be unit-tested without an X server.
/// Results are cached briefly because the probe runs on a polling loop and spawns a
/// subprocess per check.
/// </para>
/// </remarks>
public static class LinuxContextProbe
{
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromMilliseconds(1500);
    private static (bool? Fullscreen, bool? Maximized, DateTime At)? _cache;

    /// <summary>
    /// Returns true when the active X11 window carries _NET_WM_STATE_FULLSCREEN,
    /// false when it is known to not be fullscreen, and null when the state cannot be
    /// determined (no display, no xprop, Wayland-only session, non-EWMH window manager).
    /// </summary>
    public static bool? IsFullscreenActive()
    {
        var (fullscreen, _, _) = Query();
        return fullscreen;
    }

    /// <summary>
    /// Returns true when the active X11 window carries both _NET_WM_STATE_MAXIMIZED_HORZ
    /// and _NET_WM_STATE_MAXIMIZED_VERT, false when known not to be maximized, and null
    /// when the state cannot be determined (see <see cref="IsFullscreenActive"/>).
    /// </summary>
    public static bool? IsForegroundMaximized()
    {
        var (_, maximized, _) = Query();
        return maximized;
    }

    private static (bool? Fullscreen, bool? Maximized, DateTime At) Query()
    {
        var now = DateTime.UtcNow;
        if (_cache is { } cached && now - cached.At < CacheLifetime)
            return cached;

        var result = ProbeNow();
        _cache = (result.Fullscreen, result.Maximized, now);
        return (result.Fullscreen, result.Maximized, now);
    }

    private static (bool? Fullscreen, bool? Maximized) ProbeNow()
    {
        if (!OperatingSystem.IsLinux()) return (null, null);

        // Pure Wayland sessions expose no EWMH root properties.
        var sessionType = Environment.GetEnvironmentVariable("XDG_SESSION_TYPE");
        var display = Environment.GetEnvironmentVariable("DISPLAY");
        if (string.IsNullOrEmpty(display) &&
            (string.Equals(sessionType, "wayland", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(sessionType, "tty", StringComparison.OrdinalIgnoreCase)))
            return (null, null);

        var xprop = FindXprop();
        if (xprop is null) return (null, null);

        var rootOutput = RunQuiet(xprop, ["-root", "_NET_ACTIVE_WINDOW"]);
        if (!TryParseActiveWindowId(rootOutput, out var windowId))
        {
            // "No window has focus" is a definite answer: leaving a fullscreen game for an empty
            // desktop must clear the state. Anything else means the WM does not track it.
            return IsNoActiveWindow(rootOutput) ? (false, false) : (null, null);
        }

        var stateOutput = RunQuiet(xprop, ["-id", windowId, "_NET_WM_STATE"]);
        return (HasFullscreenState(stateOutput), HasMaximizedState(stateOutput));
    }

    /// <summary>
    /// Parses the <c>xprop -root _NET_ACTIVE_WINDOW</c> output and extracts the window id.
    /// Returns false when the property is missing or the value is <c>0x0</c> (no window).
    /// </summary>
    public static bool TryParseActiveWindowId(string? xpropRootOutput, out string windowId)
    {
        windowId = string.Empty;
        if (string.IsNullOrWhiteSpace(xpropRootOutput)) return false;

        foreach (var rawLine in xpropRootOutput.Split('\n'))
        {
            var line = rawLine.Trim();
            const string prefix = "_NET_ACTIVE_WINDOW(WINDOW): window id #";
            if (!line.StartsWith(prefix, StringComparison.Ordinal)) continue;

            // Some window managers list a second entry: "0x3a00007, 0x0".
            var value = line[prefix.Length..].Split(',')[0].Trim();
            if (value.Length == 0) return false;
            if (value.Equals("0x0", StringComparison.OrdinalIgnoreCase) ||
                value.Equals("0", StringComparison.OrdinalIgnoreCase))
                return false;

            windowId = value;
            return true;
        }

        return false;
    }

    /// <summary>True when the window manager tracks the active window and reports that there is none.</summary>
    public static bool IsNoActiveWindow(string? xpropRootOutput)
        => xpropRootOutput is not null &&
           System.Text.RegularExpressions.Regex.IsMatch(xpropRootOutput, @"^\s*_NET_ACTIVE_WINDOW\(WINDOW\): window id # (0x)?0\s*(,|\r?$)", System.Text.RegularExpressions.RegexOptions.Multiline);

    /// <summary>
    /// True when the <c>xprop -id … _NET_WM_STATE</c> output lists
    /// <c>_NET_WM_STATE_FULLSCREEN</c>. Returns false for missing/unknown output.
    /// </summary>
    public static bool HasFullscreenState(string? xpropStateOutput)
        => ContainsState(xpropStateOutput, "_NET_WM_STATE_FULLSCREEN");

    /// <summary>
    /// True when the output lists both <c>_NET_WM_STATE_MAXIMIZED_HORZ</c> and
    /// <c>_NET_WM_STATE_MAXIMIZED_VERT</c> (a single axis is a tiled window, not maximized).
    /// </summary>
    public static bool HasMaximizedState(string? xpropStateOutput)
        => ContainsState(xpropStateOutput, "_NET_WM_STATE_MAXIMIZED_HORZ") &&
           ContainsState(xpropStateOutput, "_NET_WM_STATE_MAXIMIZED_VERT");

    private static bool ContainsState(string? output, string state)
    {
        if (string.IsNullOrWhiteSpace(output)) return false;
        foreach (var rawLine in output.Split('\n'))
        {
            // Lines look like:  _NET_WM_STATE(ATOM) = _NET_WM_STATE_FULLSCREEN,
            //                                  _NET_WM_STATE_MAXIMIZED_HORZ
            var index = rawLine.IndexOf("=", StringComparison.Ordinal);
            var text = index >= 0 ? rawLine[(index + 1)..] : rawLine;
            if (text.Contains(state, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    private static string? FindXprop()
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "/usr/bin:/bin").Split(Path.PathSeparator))
        {
            if (string.IsNullOrEmpty(dir)) continue;
            var candidate = Path.Combine(dir, "xprop");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    private static string? RunQuiet(string executable, string[] arguments)
    {
        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = executable,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                }
            };
            foreach (var argument in arguments) process.StartInfo.ArgumentList.Add(argument);
            process.StartInfo.Environment["LC_ALL"] = "C";

            if (!process.Start()) return null;
            var output = process.StandardOutput.ReadToEnd();
            if (!process.WaitForExit(2000))
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                return null;
            }
            return process.ExitCode == 0 ? output : null;
        }
        catch
        {
            return null;
        }
    }
}
