using System.Runtime.InteropServices.WindowsRuntime;
using TrayCharge.Core.Devices;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;

namespace TrayCharge.Devices.Windows;

/// <summary>
/// Read-only BLE GATT Battery Service (0x180F / 0x2A19) reader.
/// AccessDenied (common when Windows owns the HOGP profile) is logged and skipped safely.
/// </summary>
public sealed class BleGattBatteryProvider : IDeviceProvider
{
    private readonly DiagnosticsLog _log;

    public string Name => "BleGatt";
    public bool IsSupported => OperatingSystem.IsWindows();

#pragma warning disable CS0067
    public event Action? HotplugHint;
#pragma warning restore CS0067

    public BleGattBatteryProvider(DiagnosticsLog log)
    {
        _log = log;
    }

    public async Task<IReadOnlyList<Device>> PollAsync(CancellationToken ct)
    {
        var list = new List<Device>();
        if (!IsSupported) return list;

        var now = DateTimeOffset.UtcNow;
        try
        {
            var selector = BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected);
            var infos = await DeviceInformation.FindAllAsync(selector).AsTask(ct).ConfigureAwait(false);

            foreach (var info in infos)
            {
                ct.ThrowIfCancellationRequested();
                BluetoothLEDevice? ble = null;
                try
                {
                    ble = await BluetoothLEDevice.FromIdAsync(info.Id).AsTask(ct).ConfigureAwait(false);
                    if (ble is null) continue;

                    var servicesResult = await ble.GetGattServicesForUuidAsync(
                        GattServiceUuids.Battery, BluetoothCacheMode.Uncached).AsTask(ct).ConfigureAwait(false);

                    if (servicesResult.Status == GattCommunicationStatus.AccessDenied)
                    {
                        _log.Info(Name, $"AccessDenied reading GATT battery service for '{info.Name}' (OS owns HOGP).");
                        continue;
                    }
                    if (servicesResult.Status != GattCommunicationStatus.Success || servicesResult.Services.Count == 0)
                        continue;

                    using var service = servicesResult.Services[0];
                    var charsResult = await service.GetCharacteristicsForUuidAsync(
                        GattCharacteristicUuids.BatteryLevel, BluetoothCacheMode.Uncached).AsTask(ct).ConfigureAwait(false);

                    if (charsResult.Status == GattCommunicationStatus.AccessDenied)
                    {
                        _log.Info(Name, $"AccessDenied reading BatteryLevel char for '{info.Name}'.");
                        continue;
                    }
                    if (charsResult.Status != GattCommunicationStatus.Success || charsResult.Characteristics.Count == 0)
                        continue;

                    var read = await charsResult.Characteristics[0]
                        .ReadValueAsync(BluetoothCacheMode.Uncached).AsTask(ct).ConfigureAwait(false);
                    if (read.Status != GattCommunicationStatus.Success || read.Value.Length < 1)
                        continue;

                    var bytes = read.Value.ToArray();
                    var pct = Math.Clamp((int)bytes[0], 0, 100);
                    var name = string.IsNullOrWhiteSpace(ble.Name) ? info.Name : ble.Name;
                    var cat = DeviceFingerprint.GuessCategory(name);

                    list.Add(new Device
                    {
                        Id = DeviceFingerprint.Compute(cat, "ble", null, name),
                        Name = name,
                        Category = cat,
                        BatteryPct = pct,
                        ChargingState = ChargingState.Unknown,
                        ConnectionType = ConnectionType.Bluetooth,
                        LastSeen = now,
                        IsConnected = true,
                        Source = Name
                    });
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _log.Info(Name, $"Skipped BLE device '{info.Name}': {ex.Message}");
                }
                finally
                {
                    ble?.Dispose();
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log.Warn(Name, $"BLE enumeration error: {ex.Message}");
        }

        return list;
    }

    public void Reset() { }
}
