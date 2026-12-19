namespace TrayCharge.Core.Devices;

/// <summary>
/// Direct UPower integration over the system D-Bus (org.freedesktop.UPower),
/// using the dependency-light Tmds.DBus.Protocol client instead of shelling out
/// to `upower --dump`. Works whenever a system bus socket exists, even if the
/// upower CLI utility is not installed. Falls back silently when D-Bus is
/// unavailable so LinuxSysfsProvider/UPowerProvider keep working.
/// </summary>
public sealed class UPowerDBusProvider : IDeviceProvider
{
    private const string UpowerDestination = "org.freedesktop.UPower";
    private const string UpowerPath = "/org/freedesktop/UPower";
    private const string DeviceInterface = "org.freedesktop.UPower.Device";
    private const string DefaultSystemBusAddress = "unix:path=/run/dbus/system_bus_socket";

    public string Name => "UPowerDBus";

    public bool IsSupported => OperatingSystem.IsLinux() &&
        (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DBUS_SYSTEM_BUS_ADDRESS")) ||
         File.Exists("/run/dbus/system_bus_socket"));
#pragma warning disable CS0067
    public event Action? HotplugHint;
#pragma warning restore CS0067

    public async Task<IReadOnlyList<Device>> PollAsync(CancellationToken ct)
    {
        if (!IsSupported) return [];
        try
        {
            return await QueryAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // No system bus, UPower not running, or a protocol hiccup: other providers cover these cases.
            return [];
        }
    }

    public void Reset() { }

    private static async Task<IReadOnlyList<Device>> QueryAsync(CancellationToken ct)
    {
        var address = Environment.GetEnvironmentVariable("DBUS_SYSTEM_BUS_ADDRESS");
        if (string.IsNullOrWhiteSpace(address)) address = DefaultSystemBusAddress;

        using var connection = new Tmds.DBus.Protocol.DBusConnection(address);
        await connection.ConnectAsync().ConfigureAwait(false);

        var paths = await EnumerateDevicesAsync(connection).ConfigureAwait(false);
        var now = DateTimeOffset.UtcNow;
        var devices = new List<Device>();
        foreach (var path in paths)
        {
            ct.ThrowIfCancellationRequested();
            var properties = await GetAllDevicePropertiesAsync(connection, path).ConfigureAwait(false);
            if (UPowerDeviceMapper.Map(properties, now) is { } device)
                devices.Add(device);
        }
        return devices;
    }

    // Not async: the pooled MessageWriter/MessageBuffer are ref structs and cannot span an await,
    // so the request is built synchronously and the call is returned directly.
    private static Task<List<Tmds.DBus.Protocol.ObjectPath>> EnumerateDevicesAsync(
        Tmds.DBus.Protocol.DBusConnection connection)
    {
        var writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(
            destination: UpowerDestination,
            path: UpowerPath,
            @interface: "org.freedesktop.UPower",
            signature: "",
            member: "EnumerateDevices");

        return connection.CallMethodAsync(writer.CreateMessage(), static (Tmds.DBus.Protocol.Message reply, object? _) =>
        {
            var result = new List<Tmds.DBus.Protocol.ObjectPath>();
            foreach (var path in reply.GetBodyReader().ReadArrayOfObjectPath())
                result.Add(path);
            return result;
        });
    }

    private static Task<Dictionary<string, object?>> GetAllDevicePropertiesAsync(
        Tmds.DBus.Protocol.DBusConnection connection, Tmds.DBus.Protocol.ObjectPath path)
    {
        var writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(
            destination: "org.freedesktop.DBus",
            path: path.ToString(),
            @interface: "org.freedesktop.DBus.Properties",
            signature: "s",
            member: "GetAll");
        writer.WriteString(DeviceInterface);

        return connection.CallMethodAsync(writer.CreateMessage(), static (Tmds.DBus.Protocol.Message reply, object? _) =>
        {
            var reader = reply.GetBodyReader();
            var result = new Dictionary<string, object?>(StringComparer.Ordinal);
            var end = reader.ReadDictionaryStart();
            while (reader.HasNext(end))
            {
                var key = reader.ReadString();
                result[key] = ConvertVariant(reader.ReadVariantValue());
            }
            return result;
        });
    }

    /// <summary>Converts a D-Bus variant into a plain CLR value the mapper can consume without Tmds types.</summary>
    private static object? ConvertVariant(Tmds.DBus.Protocol.VariantValue value)
    {
        switch (value.ItemType)
        {
            case Tmds.DBus.Protocol.VariantValueType.Bool: return value.GetBool();
            case Tmds.DBus.Protocol.VariantValueType.Int16: return value.GetInt16();
            case Tmds.DBus.Protocol.VariantValueType.UInt16: return value.GetUInt16();
            case Tmds.DBus.Protocol.VariantValueType.Int32: return value.GetInt32();
            case Tmds.DBus.Protocol.VariantValueType.UInt32: return value.GetUInt32();
            case Tmds.DBus.Protocol.VariantValueType.Int64: return value.GetInt64();
            case Tmds.DBus.Protocol.VariantValueType.UInt64: return value.GetUInt64();
            case Tmds.DBus.Protocol.VariantValueType.Double: return value.GetDouble();
            case Tmds.DBus.Protocol.VariantValueType.String: return value.GetString();
            default: return null;
        }
    }
}

/// <summary>
/// Pure mapping from org.freedesktop.UPower.Device properties to a <see cref="Device"/>,
/// kept free of D-Bus types so it can be unit-tested with plain dictionaries.
/// Mirrors the semantics of UPowerProvider's `upower --dump` parser.
/// </summary>
public static class UPowerDeviceMapper
{
    // UPower device types (org.freedesktop.UPower.Device "Type" property).
    private const uint TypeBattery = 2;
    private const uint TypePeripheralDevice = 5;

    /// <summary>UPower state codes: 1 Unknown, 2 Charging, 3 Discharging, 4 Empty, 5 FullyCharged, 6 PendingCharge, 7 PendingDischarge.</summary>
    internal static ChargingState MapState(long state) => state switch
    {
        2 or 6 => ChargingState.Charging,
        5 => ChargingState.Full,
        3 or 7 => ChargingState.Discharging,
        _ => ChargingState.Unknown
    };

    public static Device? Map(IReadOnlyDictionary<string, object?> properties, DateTimeOffset now)
    {
        if (!TryGetNumber(properties, "Type", out var type)) return null;
        if (type is not (TypeBattery or TypePeripheralDevice)) return null;
        if (properties.TryGetValue("IsPresent", out var present) && present is false) return null;
        if (!TryGetNumber(properties, "Percentage", out var percentage)) return null;
        if (double.IsNaN(percentage) || percentage < 0) return null;

        var pct = (int)Math.Clamp(Math.Round(percentage), 0, 100);
        var state = TryGetNumber(properties, "State", out var stateCode) ? MapState((long)stateCode) : ChargingState.Unknown;
        var vendor = ReadString(properties, "Vendor");
        var model = ReadString(properties, "Model");
        var serial = ReadString(properties, "Serial");
        var nativePath = ReadString(properties, "NativePath");

        var isPeripheral = type == TypePeripheralDevice;
        var name = !string.IsNullOrWhiteSpace(model)
            ? (!string.IsNullOrWhiteSpace(vendor) ? $"{vendor} {model}" : model)
            : nativePath ?? "UPower device";
        var category = isPeripheral ? DeviceFingerprint.GuessCategory(name) : DeviceCategory.Laptop;

        var connection = isPeripheral
            ? (nativePath?.Contains("hidpp", StringComparison.OrdinalIgnoreCase) == true ||
               nativePath?.Contains("unifying", StringComparison.OrdinalIgnoreCase) == true ||
               nativePath?.Contains("bolt", StringComparison.OrdinalIgnoreCase) == true)
                ? ConnectionType.HidWireless24Ghz
                : ConnectionType.Bluetooth
            : ConnectionType.System;

        return new Device
        {
            Id = DeviceFingerprint.Compute(category, vendor, model, serial ?? nativePath ?? name),
            Name = name,
            Category = category,
            BatteryPct = pct,
            ChargingState = state,
            ConnectionType = connection,
            LastSeen = now,
            IsConnected = true,
            Source = "UPowerDBus"
        };
    }

    private static bool TryGetNumber(IReadOnlyDictionary<string, object?> properties, string key, out double value)
    {
        value = 0;
        if (!properties.TryGetValue(key, out var raw)) return false;
        try
        {
            value = Convert.ToDouble(raw, System.Globalization.CultureInfo.InvariantCulture);
            return true;
        }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException)
        {
            return false;
        }
    }

    private static string? ReadString(IReadOnlyDictionary<string, object?> properties, string key) =>
        properties.TryGetValue(key, out var raw) ? raw as string : null;
}
