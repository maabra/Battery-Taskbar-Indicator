using TrayCharge.Core.Devices;
using Windows.Gaming.Input;
using Windows.System.Power;

namespace TrayCharge.Devices.Windows;

public sealed class GamingInputProvider : IDeviceProvider, IDisposable
{
    public string Name => "WindowsGamingInput";
    public bool IsSupported => OperatingSystem.IsWindows();

    public event Action? HotplugHint;
    private bool _subscribed;

    public GamingInputProvider()
    {
        if (IsSupported)
        {
            try
            {
                RawGameController.RawGameControllerAdded += OnChanged;
                RawGameController.RawGameControllerRemoved += OnChanged;
                _subscribed = true;
            }
            catch
            {
                // Ignore if WinRT gaming input is unavailable.
            }
        }
    }

    public Task<IReadOnlyList<Device>> PollAsync(CancellationToken ct)
    {
        var list = new List<Device>();
        if (!IsSupported) return Task.FromResult<IReadOnlyList<Device>>(list);

        var now = DateTimeOffset.UtcNow;
        try
        {
            foreach (var pad in RawGameController.RawGameControllers)
            {
                ct.ThrowIfCancellationRequested();
                var name = string.IsNullOrWhiteSpace(pad.DisplayName) ? "Game Controller" : pad.DisplayName;
                // Skip Xbox controllers already covered by XInput
                if (name.Contains("xbox", StringComparison.OrdinalIgnoreCase)) continue;

                // Battery reports are not available for every controller — many
                // third-party pads (e.g. FlyDigit in XInput/dongle mode) expose no
                // WinRT battery report. Still show the controller; the DeviceManager
                // merge prefers whichever provider actually has a battery reading.
                var report = pad.TryGetBatteryReport();

                int? pct = null;
                if (report is not null &&
                    report.RemainingCapacityInMilliwattHours.HasValue &&
                    report.FullChargeCapacityInMilliwattHours is > 0)
                {
                    pct = Math.Clamp((int)Math.Round(
                        report.RemainingCapacityInMilliwattHours.Value * 100.0 /
                        report.FullChargeCapacityInMilliwattHours.Value), 0, 100);
                }

                var charging = report is null
                    ? ChargingState.Unknown
                    : report.Status switch
                    {
                        BatteryStatus.Charging => ChargingState.Charging,
                        BatteryStatus.Discharging => ChargingState.Discharging,
                        BatteryStatus.Idle => ChargingState.Full,
                        _ => ChargingState.Unknown
                    };

                list.Add(new Device
                {
                    Id = DeviceFingerprint.Compute(DeviceCategory.Gamepad, pad.HardwareVendorId.ToString("x4"), pad.HardwareProductId.ToString("x4"), name),
                    Name = name,
                    Category = DeviceCategory.Gamepad,
                    BatteryPct = pct,
                    ChargingState = charging,
                    ConnectionType = ConnectionType.Bluetooth,
                    LastSeen = now,
                    IsConnected = true,
                    Source = Name
                });
            }
        }
        catch
        {
            // Return whatever we collected.
        }

        return Task.FromResult<IReadOnlyList<Device>>(list);
    }

    public void Reset() { }

    private void OnChanged(object? sender, RawGameController e) => HotplugHint?.Invoke();

    public void Dispose()
    {
        if (_subscribed)
        {
            RawGameController.RawGameControllerAdded -= OnChanged;
            RawGameController.RawGameControllerRemoved -= OnChanged;
            _subscribed = false;
        }
    }
}
