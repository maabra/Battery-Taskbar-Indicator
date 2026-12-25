namespace TrayCharge.Core.Devices;

public interface IDeviceProvider
{
    string Name { get; }
    bool IsSupported { get; }
    Task<IReadOnlyList<Device>> PollAsync(CancellationToken ct);
    void Reset();
    event Action? HotplugHint;
}
