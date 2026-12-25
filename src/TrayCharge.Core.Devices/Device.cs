using System.Security.Cryptography;
using System.Text;

namespace TrayCharge.Core.Devices;

public enum DeviceCategory
{
    Gamepad,
    Mouse,
    Keyboard,
    Headset,
    EarbudLeft,
    EarbudRight,
    Case,
    Stylus,
    Laptop,
    Other
}

public enum ChargingState
{
    Discharging,
    Charging,
    Full,
    Unknown
}

public enum ConnectionType
{
    Bluetooth,
    HidWireless24Ghz,
    UsbHid,
    UsbWired,
    System
}

public sealed record Device
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string? CustomAlias { get; init; }
    public DeviceCategory Category { get; init; } = DeviceCategory.Other;
    public int? BatteryPct { get; init; }
    public ChargingState ChargingState { get; init; } = ChargingState.Unknown;
    public ConnectionType ConnectionType { get; init; } = ConnectionType.Bluetooth;
    public DateTimeOffset LastSeen { get; init; } = DateTimeOffset.UtcNow;
    public int PollIntervalMs { get; init; } = 30_000;
    public int? Rssi { get; init; }
    public int? VoltageMv { get; init; }
    public bool IsConnected { get; init; } = true;

    /// <summary>True when the source only reports a few steps (XInput's empty/low/medium/full), so jumps are normal.</summary>
    public bool IsCoarseLevel { get; init; }

    /// <summary>Time to empty (or to full while charging) as reported by the operating system, when it reports one.</summary>
    public TimeSpan? TimeRemaining { get; init; }
    public string Source { get; init; } = "unknown";

    public string DisplayName => string.IsNullOrWhiteSpace(CustomAlias) ? Name : CustomAlias;

    public string ConnectionLabel => ConnectionType switch
    {
        ConnectionType.Bluetooth => "Bluetooth",
        ConnectionType.HidWireless24Ghz => "2.4 GHz receiver",
        ConnectionType.UsbHid => "USB/HID",
        ConnectionType.UsbWired => "USB cable",
        ConnectionType.System => "System",
        _ => "Other"
    };
}

/// <summary>Lenient parsing for user-entered category overrides (config values are free text).</summary>
public static class DeviceCategoryParsing
{
    private static readonly Dictionary<string, DeviceCategory> Synonyms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["earbud"] = DeviceCategory.EarbudLeft,
        ["earbuds"] = DeviceCategory.EarbudLeft,
        ["bud"] = DeviceCategory.EarbudLeft,
        ["ear"] = DeviceCategory.EarbudLeft,
        ["chargingcase"] = DeviceCategory.Case,
        ["case"] = DeviceCategory.Case,
        ["controller"] = DeviceCategory.Gamepad,
        ["pad"] = DeviceCategory.Gamepad,
        ["gamecontrollers"] = DeviceCategory.Gamepad,
        ["joystick"] = DeviceCategory.Gamepad,
        ["headphone"] = DeviceCategory.Headset,
        ["headphones"] = DeviceCategory.Headset,
        ["computer"] = DeviceCategory.Laptop,
        ["notebook"] = DeviceCategory.Laptop,
        ["pen"] = DeviceCategory.Stylus,
        ["styluspen"] = DeviceCategory.Stylus,
    };

    /// <summary>
    /// Parses free-text category names such as "earbud left", "EarbudLeft" or "game pad".
    /// Null/empty/"auto" means no override and returns false.
    /// </summary>
    public static bool TryParse(string? text, out DeviceCategory category)
    {
        category = DeviceCategory.Other;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var normalized = new string(text.Where(char.IsLetterOrDigit).ToArray());
        if (normalized.Length == 0 || normalized.Equals("auto", StringComparison.OrdinalIgnoreCase))
            return false;

        foreach (var name in Enum.GetNames<DeviceCategory>())
        {
            var compact = new string(name.Where(char.IsLetterOrDigit).ToArray());
            if (compact.Equals(normalized, StringComparison.OrdinalIgnoreCase))
            {
                category = Enum.Parse<DeviceCategory>(name);
                return true;
            }
        }

        if (Synonyms.TryGetValue(normalized, out var synonym))
        {
            category = synonym;
            return true;
        }

        // Tolerate a trailing/leading 's' on plurals like "mice"/"mouse" or "headsets".
        if (normalized.EndsWith('s') &&
            Enum.TryParse<DeviceCategory>(normalized[..^1] + string.Empty, ignoreCase: true, out var singular) &&
            Enum.IsDefined(singular))
        {
            category = singular;
            return true;
        }

        return false;
    }
}

public static class DeviceFingerprint
{
    /// <summary>
    /// Computes a stable short SHA-256 ID without including the Bluetooth MAC address,
    /// so devices re-bind across USB port changes or MAC rotation.
    /// </summary>
    public static string Compute(DeviceCategory category, string? vid, string? pid, string serialOrName)
    {
        var raw = $"{category}|{vid?.Trim().ToLowerInvariant() ?? ""}|{pid?.Trim().ToLowerInvariant() ?? ""}|{serialOrName.Trim().ToLowerInvariant()}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(hash)[..12].ToLowerInvariant();
    }

    public static DeviceCategory GuessCategory(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return DeviceCategory.Other;
        var n = name.ToLowerInvariant();

        if (n.Contains("headset") || n.Contains("headphone"))
            return DeviceCategory.Headset;

        if (n.Contains("xbox") || n.Contains("dualsense") || n.Contains("dualshock") ||
            n.Contains("controller") || n.Contains("gamepad") || n.Contains("switch pro") ||
            n.Contains("joy-con") || n.Contains("8bitdo") || n.Contains("flydigi") ||
            n.Contains("vader") || n.Contains("direwolf") || n.Contains("gamesir") ||
            n.Contains("gulikit") || n.Contains("powera") || n.Contains("easysmx"))
            return DeviceCategory.Gamepad;
        if (n.Contains("left") && (n.Contains("bud") || n.Contains("airpod")))
            return DeviceCategory.EarbudLeft;
        if (n.Contains("right") && (n.Contains("bud") || n.Contains("airpod")))
            return DeviceCategory.EarbudRight;
        if (n.Contains("case") && (n.Contains("bud") || n.Contains("airpod") || n.Contains("charge")))
            return DeviceCategory.Case;
        if (n.Contains("headset") || n.Contains("headphone") || n.Contains("arctis") ||
            n.Contains("wh-1000") || n.Contains("wf-1000") || n.Contains("airpod") ||
            n.Contains("bose") || n.Contains("audio") || n.Contains("buds") ||
            n.Contains("hyperx") || n.Contains("cloud ii") || n.Contains("cloud alpha") ||
            n.Contains("astro") || n.Contains("audeze") || n.Contains("inzone") ||
            n.Contains("jabra") || n.Contains("plantronics") || n.Contains("poly voyager") ||
            n.Contains("epos"))
            return DeviceCategory.Headset;
        if (n.Contains("mouse") || n.Contains("mx master") || n.Contains("superlight") ||
            n.Contains("viper") || n.Contains("deathadder") || n.Contains("basilisk") ||
            n.Contains("aerox") || n.Contains("pulsar") || n.Contains("lamzu") ||
            n.Contains("wlmouse") || n.Contains("finalmouse") || n.Contains("glorious model"))
            return DeviceCategory.Mouse;
        if (n.Contains("keyboard") || n.Contains("keychron") || n.Contains("mx keys") ||
            n.Contains("k380") || n.Contains("g915") || n.Contains("blackwidow") ||
            n.Contains("huntsman") || n.Contains("alloy origins") || n.Contains("apex pro"))
            return DeviceCategory.Keyboard;
        if (n.Contains("pen") || n.Contains("stylus") || n.Contains("pencil"))
            return DeviceCategory.Stylus;
        if (n.Contains("battery") || n.Contains("laptop"))
            return DeviceCategory.Laptop;

        return DeviceCategory.Other;
    }
}
