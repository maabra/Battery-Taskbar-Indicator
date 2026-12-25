using System.Runtime.InteropServices;
using TrayCharge.Core.Devices;

namespace TrayCharge.Devices.Windows;

public sealed class WindowsSystemBatteryProvider : IDeviceProvider
{
    public string Name => "WindowsSystemBattery";
    public bool IsSupported => OperatingSystem.IsWindows();

#pragma warning disable CS0067
    public event Action? HotplugHint;
#pragma warning restore CS0067

    public static bool IsBatterySaverOn()
    {
        if (!OperatingSystem.IsWindows()) return false;
        return GetSystemPowerStatus(out var s) && (s.SystemStatusFlag & 1) != 0;
    }

    public Task<IReadOnlyList<Device>> PollAsync(CancellationToken ct)
    {
        var list = new List<Device>();
        if (!IsSupported) return Task.FromResult<IReadOnlyList<Device>>(list);

        if (GetSystemPowerStatus(out var status) && status.BatteryLifePercent != 255 && (status.BatteryFlag & 128) == 0)
        {
            var charging = (status.BatteryFlag & 8) != 0
                ? ChargingState.Charging
                : (status.ACLineStatus == 1 && status.BatteryLifePercent >= 99)
                    ? ChargingState.Full
                    : ChargingState.Discharging;

            list.Add(new Device
            {
                Id = DeviceFingerprint.Compute(DeviceCategory.Laptop, "system", "host", "Internal Battery"),
                Name = "System Battery",
                Category = DeviceCategory.Laptop,
                BatteryPct = Math.Clamp((int)status.BatteryLifePercent, 0, 100),
                ChargingState = charging,
                ConnectionType = ConnectionType.System,
                // -1 means unknown or on mains power.
                TimeRemaining = charging == ChargingState.Discharging && status.BatteryLifeTime > 0
                    ? TimeSpan.FromSeconds(status.BatteryLifeTime)
                    : null,
                LastSeen = DateTimeOffset.UtcNow,
                IsConnected = true,
                Source = Name
            });
        }

        return Task.FromResult<IReadOnlyList<Device>>(list);
    }

    public void Reset() { }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SystemPowerStatus
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetSystemPowerStatus(out SystemPowerStatus lpSystemPowerStatus);
}
