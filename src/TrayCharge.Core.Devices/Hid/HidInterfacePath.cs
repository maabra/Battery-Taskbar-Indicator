namespace TrayCharge.Core.Devices.Hid;

/// <summary>Extracts vendor and product ids from Windows HID interface paths.</summary>
public static class HidInterfacePath
{
    /// <summary>
    /// USB paths carry "vid_054c&amp;pid_09cc"; Bluetooth paths carry "vid&amp;0002054c_pid&amp;09cc"
    /// (Bluetooth LE: "vid&amp;02054c"), where the digits before the last four name the id's source.
    /// </summary>
    public static bool TryParse(string path, out string vid, out string pid)
    {
        vid = Token(path, "vid") ?? "";
        pid = Token(path, "pid") ?? "";
        return vid.Length == 4 && pid.Length == 4;
    }

    private static string? Token(string path, string name)
    {
        for (var from = 0; (from = path.IndexOf(name, from, StringComparison.OrdinalIgnoreCase)) >= 0;)
        {
            from += name.Length;
            if (from >= path.Length || path[from] is not ('_' or '&')) continue;
            var start = from + 1;
            var end = start;
            while (end < path.Length && char.IsAsciiHexDigit(path[end])) end++;
            if (end - start is 4 or 6 or 8) return path[(end - 4)..end].ToLowerInvariant();
        }
        return null;
    }
}
