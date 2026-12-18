using TrayCharge.Core.Devices;
using Windows.Devices.Enumeration;

namespace TrayCharge.Devices.Windows;

/// <summary>
/// Reads DEVPKEY_Device_BatteryPercentage ({104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2)
/// across connected PnP / Bluetooth devices.
/// </summary>
public sealed class BluetoothPnpBatteryProvider : IDeviceProvider
{
    private const string BatteryPctKey = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
    private const string IsConnectedKey = "System.Devices.Aep.IsConnected";

    public string Name => "BluetoothPnP";
    public bool IsSupported => OperatingSystem.IsWindows();

#pragma warning disable CS0067
    public event Action? HotplugHint;
#pragma warning restore CS0067

    public async Task<IReadOnlyList<Device>> PollAsync(CancellationToken ct)
    {
        var list = new List<Device>();
        if (!IsSupported) return list;

        var now = DateTimeOffset.UtcNow;
        try
        {
            var devices = await DeviceInformation.FindAllAsync(
                string.Empty,
                [BatteryPctKey, IsConnectedKey],
                DeviceInformationKind.Device).AsTask(ct).ConfigureAwait(false);

            var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var info in devices)
            {
                ct.ThrowIfCancellationRequested();
                if (!info.Properties.TryGetValue(BatteryPctKey, out var rawPct) || rawPct is not byte pct)
                    continue;

                if (info.Properties.TryGetValue(IsConnectedKey, out var connObj) && connObj is bool isConn && !isConn)
                    continue;

                var name = string.IsNullOrWhiteSpace(info.Name) ? "Bluetooth Device" : info.Name.Trim();
                if (!seenNames.Add(name)) continue;

                var category = DeviceFingerprint.GuessCategory(name);
                list.Add(new Device
                {
                    Id = DeviceFingerprint.Compute(category, null, null, name),
                    Name = name,
                    Category = category,
                    BatteryPct = Math.Clamp((int)pct, 0, 100),
                    ChargingState = ChargingState.Unknown,
                    ConnectionType = ConnectionType.Bluetooth,
                    LastSeen = now,
                    IsConnected = true,
                    Source = Name
                });
            }
        }
        catch
        {
            // Never propagate WinRT enumeration failures.
        }

        return list;
    }

    public void Reset() { }
}
