namespace TrayCharge.Core.Devices;

public sealed class SimulatedProvider : IDeviceProvider
{
    public string Name => "Simulated";
    public bool IsSupported => true;

#pragma warning disable CS0067
    public event Action? HotplugHint;
#pragma warning restore CS0067

    private readonly List<SimState> _states =
    [
        new(DeviceCategory.Gamepad, "Xbox Wireless Controller", "045e", "0b13", 68, ChargingState.Discharging, ConnectionType.Bluetooth, -54, 4020),
        new(DeviceCategory.Mouse, "Logitech G Pro X Superlight", "046d", "c547", 15, ChargingState.Discharging, ConnectionType.HidWireless24Ghz, -42, 3690),
        new(DeviceCategory.Keyboard, "Keychron Q1 Max", "3434", "0810", 84, ChargingState.Charging, ConnectionType.UsbWired, null, 4150),
        new(DeviceCategory.Headset, "Arctis Nova Pro", "1038", "12e0", 52, ChargingState.Discharging, ConnectionType.HidWireless24Ghz, -61, 3890),
        new(DeviceCategory.EarbudLeft, "Buds Pro (L)", "04e8", "a013", 91, ChargingState.Discharging, ConnectionType.Bluetooth, -48, 4110),
        new(DeviceCategory.EarbudRight, "Buds Pro (R)", "04e8", "a013", 89, ChargingState.Discharging, ConnectionType.Bluetooth, -49, 4090),
        new(DeviceCategory.Case, "Buds Pro Case", "04e8", "a013", 100, ChargingState.Full, ConnectionType.Bluetooth, -47, 4200),
    ];

    private int _tick;

    public Task<IReadOnlyList<Device>> PollAsync(CancellationToken ct)
    {
        _tick++;
        var now = DateTimeOffset.UtcNow;
        var list = new List<Device>(_states.Count);

        foreach (var s in _states)
        {
            // Gently drift battery levels on every other poll so live UI updates are visible
            if (_tick % 2 == 0)
            {
                if (s.Charging == ChargingState.Charging)
                    s.Pct = s.Pct >= 100 ? 100 : s.Pct + 1;
                else if (s.Charging == ChargingState.Discharging)
                    s.Pct = s.Pct <= 3 ? 95 : s.Pct - 1;
            }

            list.Add(new Device
            {
                Id = DeviceFingerprint.Compute(s.Category, s.Vid, s.Pid, s.Name),
                Name = s.Name,
                Category = s.Category,
                BatteryPct = s.Pct,
                ChargingState = s.Charging,
                ConnectionType = s.Conn,
                LastSeen = now,
                Rssi = s.Rssi,
                VoltageMv = s.VoltageMv,
                IsConnected = true,
                Source = Name
            });
        }

        return Task.FromResult<IReadOnlyList<Device>>(list);
    }

    public void Reset() => _tick = 0;

    private sealed class SimState(
        DeviceCategory category, string name, string vid, string pid,
        int pct, ChargingState charging, ConnectionType conn, int? rssi, int? voltageMv)
    {
        public DeviceCategory Category { get; } = category;
        public string Name { get; } = name;
        public string Vid { get; } = vid;
        public string Pid { get; } = pid;
        public int Pct { get; set; } = pct;
        public ChargingState Charging { get; } = charging;
        public ConnectionType Conn { get; } = conn;
        public int? Rssi { get; } = rssi;
        public int? VoltageMv { get; } = voltageMv;
    }
}
