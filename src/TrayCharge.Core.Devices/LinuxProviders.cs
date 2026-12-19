namespace TrayCharge.Core.Devices;

/// <summary>
/// Linux /sys/class/power_supply/* battery scanner (implemented, untested on Linux).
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

            var category = isPeripheral ? DeviceFingerprint.GuessCategory(name) : DeviceCategory.Laptop;
            var charging = status switch
            {
                "charging" => ChargingState.Charging,
                "full" => ChargingState.Full,
                "discharging" => ChargingState.Discharging,
                _ => ChargingState.Unknown
            };

            results.Add(new Device
            {
                Id = DeviceFingerprint.Compute(category, manufacturer, model, serial ?? entryName),
                Name = name,
                Category = category,
                BatteryPct = pct.Value,
                ChargingState = charging,
                ConnectionType = isPeripheral ? ConnectionType.Bluetooth : ConnectionType.System,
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

    private static void AddBattery(IReadOnlyList<string> lines, ICollection<Device> devices, DateTimeOffset now)
    {
        var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var isBattery = false;
        foreach (var line in lines.Skip(1))
        {
            var trimmed = line.Trim();
            if (trimmed.Equals("battery", StringComparison.OrdinalIgnoreCase))
            {
                isBattery = true;
                continue;
            }

            var colon = trimmed.IndexOf(':');
            if (colon > 0)
                properties[trimmed[..colon].Trim()] = trimmed[(colon + 1)..].Trim();
        }

        if (!isBattery || properties.TryGetValue("present", out var present) && present.Equals("no", StringComparison.OrdinalIgnoreCase))
            return;
        if (!properties.TryGetValue("percentage", out var percentage)) return;

        var number = percentage.TrimEnd().TrimEnd('%').Trim();
        if (!double.TryParse(number, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var pct))
            return;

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
        var category = isSystemBattery ? DeviceCategory.Laptop : DeviceFingerprint.GuessCategory(name);
        var charging = state?.ToLowerInvariant() switch
        {
            "charging" or "pending-charge" => ChargingState.Charging,
            "fully-charged" or "full" => ChargingState.Full,
            "discharging" or "pending-discharge" => ChargingState.Discharging,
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
            Id = DeviceFingerprint.Compute(category, manufacturer, model, serial ?? nativePath ?? name),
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

// TODO(M6): Implement BlueZ D-Bus GATT battery provider (org.bluez.Battery1).
public sealed class BlueZProvider : IDeviceProvider
{
    public string Name => "BlueZ (stub)";
    public bool IsSupported => false;
#pragma warning disable CS0067
    public event Action? HotplugHint;
#pragma warning restore CS0067
    public Task<IReadOnlyList<Device>> PollAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<Device>>([]);
    public void Reset() { }
}
