namespace TrayCharge.Core.Devices;

/// <summary>
/// Linux /sys/class/power_supply/* battery scanner.
/// Reads capacity or charge/energy ratios, plus status, type, scope, model_name, manufacturer, and serial_number.
/// </summary>
public sealed class LinuxSysfsProvider : IDeviceProvider
{
    public string Name => "LinuxSysfs";
    public bool IsSupported => OperatingSystem.IsLinux() && Directory.Exists("/sys/class/power_supply");

#pragma warning disable CS0067
    public event Action? HotplugHint;
#pragma warning restore CS0067

    public Task<IReadOnlyList<Device>> PollAsync(CancellationToken ct)
    {
        var results = new List<Device>();
        if (!IsSupported) return Task.FromResult<IReadOnlyList<Device>>(results);

        var now = DateTimeOffset.UtcNow;
        foreach (var dir in Directory.EnumerateDirectories("/sys/class/power_supply"))
        {
            ct.ThrowIfCancellationRequested();
            var pct = ReadPercentage(dir);
            if (!pct.HasValue) continue;

            var status = ReadTrim(Path.Combine(dir, "status"))?.ToLowerInvariant();
            var type = ReadTrim(Path.Combine(dir, "type"))?.ToLowerInvariant();
            var scope = ReadTrim(Path.Combine(dir, "scope"))?.ToLowerInvariant();
            var model = ReadTrim(Path.Combine(dir, "model_name"));
            var manufacturer = ReadTrim(Path.Combine(dir, "manufacturer"));
            var serial = ReadTrim(Path.Combine(dir, "serial_number"));
            var entryName = Path.GetFileName(dir);

            var isPeripheral = scope == "device";
            if (!isPeripheral && type != "battery") continue;

            var name = !string.IsNullOrWhiteSpace(model)
                ? (!string.IsNullOrWhiteSpace(manufacturer) ? $"{manufacturer} {model}" : model)
                : entryName;

            // The kernel names HID batteries after the bus: "hidpp_battery_0", "hid-aa:bb:...-battery".
            var isReceiver = entryName.StartsWith("hidpp", StringComparison.OrdinalIgnoreCase);
            var category = isPeripheral ? DeviceFingerprint.GuessCategory(name) : DeviceCategory.Laptop;
            var charging = status switch
            {
                "charging" => ChargingState.Charging,
                "full" => ChargingState.Full,
                "discharging" => ChargingState.Discharging,
                "not charging" => ChargingState.Full, // on mains, held at the charge limit
                _ => ChargingState.Unknown
            };

            results.Add(new Device
            {
                Id = DeviceFingerprint.Compute(category, manufacturer, model, serial ?? entryName),
                Name = name,
                Category = category,
                BatteryPct = pct.Value,
                ChargingState = charging,
                ConnectionType = !isPeripheral ? ConnectionType.System
                    : isReceiver ? ConnectionType.HidWireless24Ghz : ConnectionType.Bluetooth,
                LastSeen = now,
                IsConnected = true,
                Source = Name
            });
        }

        return Task.FromResult<IReadOnlyList<Device>>(results);
    }

    public void Reset() { }

    private static string? ReadTrim(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
        }
        catch
        {
            return null;
        }
    }

    private static int? ReadPercentage(string dir)
    {
        var capacity = ReadTrim(Path.Combine(dir, "capacity"));
        if (int.TryParse(capacity, out var pct))
            return Math.Clamp(pct, 0, 100);

        var ratio = TryReadRatio(dir, "energy_now", "energy_full") ??
                    TryReadRatio(dir, "charge_now", "charge_full");
        return ratio.HasValue ? (int)Math.Clamp(decimal.Round(ratio.Value, 0, MidpointRounding.AwayFromZero), 0, 100) : null;
    }

    private static decimal? TryReadRatio(string dir, string currentFile, string fullFile)
    {
        var currentText = ReadTrim(Path.Combine(dir, currentFile));
        var fullText = ReadTrim(Path.Combine(dir, fullFile));
        const System.Globalization.NumberStyles style = System.Globalization.NumberStyles.Float;
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        if (!decimal.TryParse(currentText, style, culture, out var current) || current < 0 ||
            !decimal.TryParse(fullText, style, culture, out var full) || full <= 0)
            return null;

        return current * 100m / full;
    }
}

/// <summary>
/// Reads UPower's device snapshot through its command-line client. This keeps the core dependency-free;
/// systems without the `upower` utility continue to use LinuxSysfsProvider.
/// </summary>
public sealed class UPowerProvider : IDeviceProvider
{
    public string Name => "UPower";
    public bool IsSupported => OperatingSystem.IsLinux() && FindExecutable("upower") is not null;
#pragma warning disable CS0067
    public event Action? HotplugHint;
#pragma warning restore CS0067

    public async Task<IReadOnlyList<Device>> PollAsync(CancellationToken ct)
    {
        var executable = FindExecutable("upower");
        if (!OperatingSystem.IsLinux() || executable is null)
            return [];

        using var process = new System.Diagnostics.Process
        {
            StartInfo = new System.Diagnostics.ProcessStartInfo
            {
                FileName = executable,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            }
        };
        process.StartInfo.ArgumentList.Add("--dump");
        process.StartInfo.Environment["LC_ALL"] = "C";

        try
        {
            if (!process.Start()) return [];
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return [];
        }

        var outputTask = process.StandardOutput.ReadToEndAsync(ct);
        var errorTask = process.StandardError.ReadToEndAsync(ct);
        try
        {
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw;
        }

        var output = await outputTask.ConfigureAwait(false);
        _ = await errorTask.ConfigureAwait(false);
        if (process.ExitCode != 0) return [];
        return ParseDump(output, DateTimeOffset.UtcNow);
    }

    public void Reset() { }

    internal static IReadOnlyList<Device> ParseDump(string output, DateTimeOffset now)
    {
        var devices = new List<Device>();
        List<string>? block = null;

        foreach (var line in output.Split('\n'))
        {
            if (line.StartsWith("Device:", StringComparison.Ordinal))
            {
                if (block is not null) AddBattery(block, devices, now);
                block = [line];
            }
            else if (block is not null)
            {
                block.Add(line.TrimEnd('\r'));
            }
        }

        if (block is not null) AddBattery(block, devices, now);
        return devices;
    }

    // Section headers `upower --dump` prints above the battery properties of each device kind.
    private static readonly Dictionary<string, DeviceCategory> KindCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        ["battery"] = DeviceCategory.Other, ["mouse"] = DeviceCategory.Mouse, ["touchpad"] = DeviceCategory.Mouse,
        ["keyboard"] = DeviceCategory.Keyboard, ["gaming-input"] = DeviceCategory.Gamepad, ["pen"] = DeviceCategory.Stylus,
        ["headset"] = DeviceCategory.Headset, ["headphones"] = DeviceCategory.Headset, ["phone"] = DeviceCategory.Other,
        ["tablet"] = DeviceCategory.Other, ["media-player"] = DeviceCategory.Other, ["speakers"] = DeviceCategory.Other,
        ["other-audio"] = DeviceCategory.Other, ["wearable"] = DeviceCategory.Other, ["remote-control"] = DeviceCategory.Other,
        ["bluetooth-generic"] = DeviceCategory.Other, ["pda"] = DeviceCategory.Other, ["camera"] = DeviceCategory.Other,
        ["toy"] = DeviceCategory.Other
    };

    private static void AddBattery(IReadOnlyList<string> lines, ICollection<Device> devices, DateTimeOffset now)
    {
        var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // UPower's aggregate "DisplayDevice" repeats the real batteries.
        if (lines[0].TrimEnd().EndsWith("/DisplayDevice", StringComparison.Ordinal)) return;

        DeviceCategory? kind = null;
        foreach (var line in lines.Skip(1))
        {
            var trimmed = line.Trim();
            if (kind is null && KindCategories.TryGetValue(trimmed, out var kindCategory))
            {
                kind = kindCategory;
                continue;
            }

            var colon = trimmed.IndexOf(':');
            if (colon > 0)
                properties[trimmed[..colon].Trim()] = trimmed[(colon + 1)..].Trim();
        }

        if (kind is null || properties.TryGetValue("present", out var present) && present.Equals("no", StringComparison.OrdinalIgnoreCase))
            return;
        if (!properties.TryGetValue("percentage", out var percentage)) return;

        // "50% (should be ignored)" accompanies devices that only report a level word.
        var number = percentage.Split('%')[0].Trim();
        if (!double.TryParse(number, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var pct))
            return;

        int? coarse = properties.TryGetValue("battery-level", out var levelText)
            ? levelText.ToLowerInvariant() switch
            {
                "critical" => 5, "low" => 15, "normal" => 55, "high" => 80, "full" => 100, _ => null
            }
            : null;
        if (coarse.HasValue) pct = coarse.Value;

        properties.TryGetValue("native-path", out var nativePath);
        properties.TryGetValue("vendor", out var manufacturer);
        properties.TryGetValue("model", out var model);
        properties.TryGetValue("serial", out var serial);
        properties.TryGetValue("power supply", out var powerSupply);
        properties.TryGetValue("state", out var state);

        var isSystemBattery = powerSupply?.Equals("yes", StringComparison.OrdinalIgnoreCase) == true;
        var name = !string.IsNullOrWhiteSpace(model)
            ? (!string.IsNullOrWhiteSpace(manufacturer) ? $"{manufacturer} {model}" : model)
            : nativePath ?? "UPower battery";
        var idCategory = isSystemBattery ? DeviceCategory.Laptop : DeviceFingerprint.GuessCategory(name);
        var category = isSystemBattery || kind == DeviceCategory.Other ? idCategory : kind.Value;
        var charging = state?.ToLowerInvariant() switch
        {
            "charging" or "pending-charge" => ChargingState.Charging,
            "fully-charged" or "full" => ChargingState.Full,
            "discharging" or "pending-discharge" or "empty" => ChargingState.Discharging,
            _ => ChargingState.Unknown
        };

        var connection = isSystemBattery
            ? ConnectionType.System
            : (nativePath?.Contains("hidpp", StringComparison.OrdinalIgnoreCase) == true ||
               nativePath?.Contains("unifying", StringComparison.OrdinalIgnoreCase) == true ||
               nativePath?.Contains("bolt", StringComparison.OrdinalIgnoreCase) == true)
                ? ConnectionType.HidWireless24Ghz
                : ConnectionType.Bluetooth;

        devices.Add(new Device
        {
            Id = DeviceFingerprint.Compute(idCategory, manufacturer, model, serial ?? nativePath ?? name),
            IsCoarseLevel = coarse.HasValue,
            Name = name,
            Category = category,
            BatteryPct = Math.Clamp((int)Math.Round(pct), 0, 100),
            ChargingState = charging,
            ConnectionType = connection,
            LastSeen = now,
            IsConnected = true,
            Source = "UPower"
        });
    }

    private static string? FindExecutable(string name)
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(path)) return null;
        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(directory, name);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }
}

/// <summary>
/// Reads connected BlueZ Battery1 objects through the standard busctl client. This keeps
/// the core free of a D-Bus package dependency and works on typical systemd Linux desktops.
/// </summary>
public sealed class BlueZProvider : IDeviceProvider
{
    public string Name => "BlueZ";
    public bool IsSupported => OperatingSystem.IsLinux() && FindBusctl() is not null;
#pragma warning disable CS0067
    public event Action? HotplugHint;
#pragma warning restore CS0067

    public async Task<IReadOnlyList<Device>> PollAsync(CancellationToken ct)
    {
        if (!OperatingSystem.IsLinux()) return [];
        var busctl = FindBusctl();
        if (busctl is null) return [];

        var paths = await RunBusctl(busctl, ["--system", "--no-pager", "tree", "--list", "org.bluez"], ct)
            .ConfigureAwait(false);
        if (paths is null) return [];

        var devices = new List<Device>();
        var seenDevices = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in paths.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            ct.ThrowIfCancellationRequested();
            if (!path.StartsWith("/org/bluez/hci", StringComparison.Ordinal) ||
                !path.Contains("/dev_", StringComparison.Ordinal) ||
                path.Contains("/service", StringComparison.OrdinalIgnoreCase) ||
                path.Contains("/char", StringComparison.OrdinalIgnoreCase) ||
                path.Contains("/desc", StringComparison.OrdinalIgnoreCase)) continue;

            var pctText = await GetProperty(busctl, path, "org.bluez.Battery1", "Percentage", ct).ConfigureAwait(false);
            if (pctText is null || !TryReadBusctlByte(pctText, out var pct) || pct > 100) continue;

            var devicePath = await GetProperty(busctl, path, "org.bluez.Battery1", "Device", ct).ConfigureAwait(false);
            var identityPath = TryReadObjectPath(devicePath) ?? path;
            var connectedText = await GetProperty(busctl, identityPath, "org.bluez.Device1", "Connected", ct).ConfigureAwait(false);
            if (!TryReadBusctlBoolean(connectedText, out var connected) || !connected) continue;

            var aliasText = await GetProperty(busctl, identityPath, "org.bluez.Device1", "Alias", ct).ConfigureAwait(false);
            var addressText = await GetProperty(busctl, identityPath, "org.bluez.Device1", "Address", ct).ConfigureAwait(false);
            var alias = TryReadBusctlString(aliasText);
            var address = TryReadBusctlString(addressText);
            var stableKey = address ?? identityPath;
            if (!seenDevices.Add(stableKey)) continue;
            var name = string.IsNullOrWhiteSpace(alias) ? "Bluetooth device" : alias;
            var category = DeviceFingerprint.GuessCategory(name);
            devices.Add(new Device
            {
                Id = DeviceFingerprint.Compute(category, "bluez", null, stableKey),
                Name = name,
                Category = category,
                BatteryPct = pct,
                ConnectionType = ConnectionType.Bluetooth,
                LastSeen = DateTimeOffset.UtcNow,
                IsConnected = true,
                Source = Name
            });
        }
        return devices;
    }

    public void Reset() { }

    internal static bool TryReadBusctlByte(string text, out int value)
    {
        value = 0;
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length == 2 && parts[0] == "y" && int.TryParse(parts[1], out value);
    }

    internal static bool TryReadBusctlBoolean(string? text, out bool value)
    {
        value = false;
        if (text is null) return false;
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length == 2 && parts[0] == "b" && bool.TryParse(parts[1], out value);
    }

    internal static string? TryReadObjectPath(string? text)
    {
        if (text is null) return null;
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length == 2 && parts[0] == "o" && parts[1].StartsWith("/org/bluez/", StringComparison.Ordinal)
            ? parts[1] : null;
    }

    internal static string? TryReadBusctlString(string? text)
    {
        if (text is null) return null;
        var firstSpace = text.IndexOf(' ');
        if (firstSpace < 0 || text[..firstSpace] != "s") return null;
        var value = text[(firstSpace + 1)..].Trim();
        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
            return value[1..^1].Replace("\\\"", "\"").Replace("\\\\", "\\");
        return value;
    }

    private static async Task<string?> GetProperty(string busctl, string path, string iface, string property, CancellationToken ct) =>
        await RunBusctl(busctl, ["--system", "--no-pager", "get-property", "org.bluez", path, iface, property], ct).ConfigureAwait(false);

    private static async Task<string?> RunBusctl(string busctl, IReadOnlyList<string> args, CancellationToken ct)
    {
        using var process = new System.Diagnostics.Process
        {
            StartInfo = new System.Diagnostics.ProcessStartInfo
            {
                FileName = busctl, UseShellExecute = false, RedirectStandardOutput = true,
                RedirectStandardError = true, CreateNoWindow = true
            }
        };
        foreach (var arg in args) process.StartInfo.ArgumentList.Add(arg);
        try { if (!process.Start()) return null; }
        catch (System.ComponentModel.Win32Exception) { return null; }
        var outputTask = process.StandardOutput.ReadToEndAsync(ct);
        var errorTask = process.StandardError.ReadToEndAsync(ct);
        try { await process.WaitForExitAsync(ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { try { process.Kill(true); } catch { } throw; }
        var output = await outputTask.ConfigureAwait(false);
        _ = await errorTask.ConfigureAwait(false);
        return process.ExitCode == 0 ? output.Trim() : null;
    }

    private static string? FindBusctl()
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(path)) return null;
        return path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(dir => Path.Combine(dir, "busctl"))
            .FirstOrDefault(File.Exists);
    }
}
