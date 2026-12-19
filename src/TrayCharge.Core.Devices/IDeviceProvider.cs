namespace TrayCharge.Core.Devices;

public interface IDeviceProvider
{
    string Name { get; }
    bool IsSupported { get; }
    Task<IReadOnlyList<Device>> PollAsync(CancellationToken ct);
    void Reset();
    event Action? HotplugHint;
}

/// <summary>
/// Vendor-specific HID battery protocol contract (roadmap stubs, milestone M6:
/// Logitech HID++, DualSense, DualShock 4, Switch Pro, AirPods).
/// The working registry for protocols that are implemented today (ATK/VXE receivers,
/// Flydigi DInput pads) is <see cref="IVendorBatteryProtocol"/> in VendorHidProtocols.cs.
/// SAFETY RULE: Implementations must ONLY perform read-only queries against
/// allowlisted battery input/feature report IDs. Arbitrary write or firmware
/// flash commands are strictly forbidden so dongles cannot be bricked.
/// </summary>
public interface IVendorHidProtocol
{
    string ProtocolName { get; }
    IReadOnlySet<byte> ReadOnlyAllowedReportIds { get; }
    ushort[] SupportedVendorIds { get; }
    Task<Device?> TryReadBatteryAsync(ushort vid, ushort pid, CancellationToken ct);
}

// TODO(M6): Implement read-only HID++ 2.0 feature 0x1000/0x1004 battery queries.
public sealed class LogitechHidPP20Protocol : IVendorHidProtocol
{
    public string ProtocolName => "Logitech HID++ 2.0 (stub)";
    public IReadOnlySet<byte> ReadOnlyAllowedReportIds { get; } = new HashSet<byte> { 0x10, 0x11 };
    public ushort[] SupportedVendorIds => [0x046D];
    public Task<Device?> TryReadBatteryAsync(ushort vid, ushort pid, CancellationToken ct) => Task.FromResult<Device?>(null);
}

// TODO(M6): Implement read-only Sony DualSense USB/BT input report battery parsing.
public sealed class DualSenseProtocol : IVendorHidProtocol
{
    public string ProtocolName => "Sony DualSense (stub)";
    public IReadOnlySet<byte> ReadOnlyAllowedReportIds { get; } = new HashSet<byte> { 0x01, 0x31 };
    public ushort[] SupportedVendorIds => [0x054C];
    public Task<Device?> TryReadBatteryAsync(ushort vid, ushort pid, CancellationToken ct) => Task.FromResult<Device?>(null);
}

// TODO(M6): Implement read-only Sony DualShock 4 input report battery parsing.
public sealed class DualShock4Protocol : IVendorHidProtocol
{
    public string ProtocolName => "Sony DualShock 4 (stub)";
    public IReadOnlySet<byte> ReadOnlyAllowedReportIds { get; } = new HashSet<byte> { 0x01, 0x11 };
    public ushort[] SupportedVendorIds => [0x054C];
    public Task<Device?> TryReadBatteryAsync(ushort vid, ushort pid, CancellationToken ct) => Task.FromResult<Device?>(null);
}

// TODO(M6): Implement read-only Nintendo Switch Pro / Joy-Con battery status report parsing.
public sealed class SwitchProProtocol : IVendorHidProtocol
{
    public string ProtocolName => "Nintendo Switch Pro (stub)";
    public IReadOnlySet<byte> ReadOnlyAllowedReportIds { get; } = new HashSet<byte> { 0x21, 0x30 };
    public ushort[] SupportedVendorIds => [0x057E];
    public Task<Device?> TryReadBatteryAsync(ushort vid, ushort pid, CancellationToken ct) => Task.FromResult<Device?>(null);
}

// TODO(M6): Implement read-only Apple AirPods BLE advertisement manufacturer data (L/R/Case).
public sealed class AirPodsProtocol : IVendorHidProtocol
{
    public string ProtocolName => "Apple AirPods (stub)";
    public IReadOnlySet<byte> ReadOnlyAllowedReportIds { get; } = new HashSet<byte>();
    public ushort[] SupportedVendorIds => [0x004C];
    public Task<Device?> TryReadBatteryAsync(ushort vid, ushort pid, CancellationToken ct) => Task.FromResult<Device?>(null);
}
