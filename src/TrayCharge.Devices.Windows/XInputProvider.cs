using System.Runtime.InteropServices;
using TrayCharge.Core.Devices;

namespace TrayCharge.Devices.Windows;

public sealed class XInputProvider : IDeviceProvider
{
    public string Name => "XInput";
    public bool IsSupported => OperatingSystem.IsWindows();

#pragma warning disable CS0067
    public event Action? HotplugHint;
#pragma warning restore CS0067

    private const byte BatteryDevtypeGamepad = 0x00;
    private const byte BatteryTypeDisconnected = 0x00;
    private const byte BatteryTypeWired = 0x01;

    public Task<IReadOnlyList<Device>> PollAsync(CancellationToken ct)
    {
        var list = new List<Device>();
        if (!IsSupported) return Task.FromResult<IReadOnlyList<Device>>(list);

        var now = DateTimeOffset.UtcNow;
        for (uint i = 0; i < 4; i++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (XInputGetState(i, out _) != 0) continue;
                if (XInputGetBatteryInformation(i, BatteryDevtypeGamepad, out var info) != 0) continue;
                if (info.BatteryType == BatteryTypeDisconnected) continue;

                var isWired = info.BatteryType == BatteryTypeWired;
                int? pct = info.BatteryLevel switch
                {
                    0 => 5,
                    1 => 30,
                    2 => 65,
                    3 => 100,
                    _ => null
                };

                var name = $"Xbox Controller #{i + 1}";
                list.Add(new Device
                {
                    Id = DeviceFingerprint.Compute(DeviceCategory.Gamepad, "045e", "xinput", $"slot-{i}"),
                    Name = name,
                    Category = DeviceCategory.Gamepad,
                    BatteryPct = isWired ? 100 : pct,
                    ChargingState = isWired ? ChargingState.Charging : ChargingState.Discharging,
                    ConnectionType = isWired ? ConnectionType.UsbWired : ConnectionType.HidWireless24Ghz,
                    LastSeen = now,
                    IsConnected = true,
                    Source = Name
                });
            }
            catch (DllNotFoundException)
            {
                break;
            }
            catch
            {
                // Ignore individual slot errors.
            }
        }

        return Task.FromResult<IReadOnlyList<Device>>(list);
    }

    public void Reset() { }

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputGamepad
    {
        public ushort wButtons;
        public byte bLeftTrigger;
        public byte bRightTrigger;
        public short sThumbLX;
        public short sThumbLY;
        public short sThumbRX;
        public short sThumbRY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputState
    {
        public uint dwPacketNumber;
        public XInputGamepad Gamepad;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputBatteryInformation
    {
        public byte BatteryType;
        public byte BatteryLevel;
    }

    [DllImport("xinput1_4.dll")]
    private static extern uint XInputGetState(uint dwUserIndex, out XInputState pState);

    [DllImport("xinput1_4.dll")]
    private static extern uint XInputGetBatteryInformation(uint dwUserIndex, byte devType, out XInputBatteryInformation pBatteryInformation);
}
