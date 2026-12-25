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

        // Best-effort real names for XInput slots via the legacy Gamepad API, so
        // third-party pads (e.g. FlyDigit) show as themselves instead of
        // "Xbox Controller #N". Index order normally matches XInput slots.
        var slotNames = new List<string>();
        try
        {
            foreach (var pad in global::Windows.Gaming.Input.Gamepad.Gamepads)
                // DisplayName is not in every Windows SDK projection; resolve it reflectively.
                slotNames.Add(pad.GetType().GetProperty("DisplayName")?.GetValue(pad) as string ?? string.Empty);
        }
        catch
        {
            // Legacy Gamepad API unavailable; fall back to slot numbering.
        }

        for (uint i = 0; i < 4; i++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (XInputGetState(i, out _) != 0) continue;

                int? pct = null;
                var charging = ChargingState.Unknown;
                var isWired = false;

                // Battery info is optional: many third-party XInput pads (FlyDigit,
                // PowerA, etc.) fail XInputGetBatteryInformation or report
                // "disconnected" even while working. The controller is still shown,
                // just without a percentage, and the DeviceManager merge upgrades
                // the entry if another provider has a real reading.
                if (XInputGetBatteryInformation(i, BatteryDevtypeGamepad, out var info) == 0)
                {
                    if (info.BatteryType == BatteryTypeWired)
                    {
                        // No battery level exists on a cable, and many 2.4 GHz dongles claim to be
                        // wired too, so the level stays unknown instead of a made-up 100 %.
                        isWired = true;
                    }
                    else if (info.BatteryType != BatteryTypeDisconnected)
                    {
                        pct = info.BatteryLevel switch
                        {
                            0 => 5,
                            1 => 30,
                            2 => 65,
                            3 => 100,
                            _ => null
                        };
                        charging = ChargingState.Discharging;
                    }
                }

                var name = i < slotNames.Count && !string.IsNullOrWhiteSpace(slotNames[(int)i])
                    ? slotNames[(int)i]
                    : $"Controller #{i + 1}";

                list.Add(new Device
                {
                    Id = DeviceFingerprint.Compute(DeviceCategory.Gamepad, "045e", "xinput", $"slot-{i}"),
                    Name = name,
                    Category = DeviceCategory.Gamepad,
                    BatteryPct = pct,
                    ChargingState = charging,
                    ConnectionType = isWired ? ConnectionType.UsbWired : ConnectionType.HidWireless24Ghz,
                    LastSeen = now,
                    IsConnected = true,
                    // XInput only knows four steps: empty, low, medium, full.
                    IsCoarseLevel = pct.HasValue,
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
