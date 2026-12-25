using TrayCharge.Core.Devices;
using TrayCharge.Core.Devices.Hid;

namespace TrayCharge.App;

/// <summary>
/// The battery sources in order of preference: when two of them see the same device, the earlier
/// one provides its identity and the later one only fills gaps.
/// </summary>
internal static class ProviderCatalog
{
    public static List<IDeviceProvider> Create(DiagnosticsLog log) =>
    [
        new HeadsetControlProvider(log),
#if WINDOWS
        new TrayCharge.Devices.Windows.WindowsSystemBatteryProvider(),
        new TrayCharge.Devices.Windows.XInputProvider(),
        new TrayCharge.Devices.Windows.GamingInputProvider(),
        new TrayCharge.Devices.Windows.BluetoothPnpBatteryProvider(),
        new TrayCharge.Devices.Windows.BleGattBatteryProvider(log),
        new TrayCharge.Devices.Windows.VendorHidBatteryProvider(log),
#endif
        new LinuxSysfsProvider(),
        new UPowerDBusProvider(),
        new UPowerProvider(),
        new BlueZProvider(),
        new LinuxHidrawProvider(log),
        new MacIoRegProvider(),
        new MacGameControllerProvider(log),
        new MacCoreBluetoothProvider(log),
    ];
}
