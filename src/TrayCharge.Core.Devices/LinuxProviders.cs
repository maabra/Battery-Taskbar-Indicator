namespace TrayCharge.Core.Devices;

/// <summary>
/// Linux /sys/class/power_supply/* battery scanner (implemented, untested on Linux).
/// Reads capacity, status, type, scope, model_name, manufacturer, and serial_number.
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
            var capText = ReadTrim(Path.Combine(dir, "capacity"));
            if (!int.TryParse(capText, out var pct)) continue;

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
                BatteryPct = Math.Clamp(pct, 0, 100),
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
}

// TODO(M6): Implement UPower D-Bus provider (org.freedesktop.UPower) for BT/Unifying/Bolt devices.
public sealed class UPowerProvider : IDeviceProvider
{
    public string Name => "UPower (stub)";
    public bool IsSupported => false;
#pragma warning disable CS0067
    public event Action? HotplugHint;
#pragma warning restore CS0067
    public Task<IReadOnlyList<Device>> PollAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<Device>>([]);
    public void Reset() { }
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
