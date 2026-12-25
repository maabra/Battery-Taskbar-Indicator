using TrayCharge.Core.Devices;
using TrayCharge.Core.Devices.Hid;
using Windows.Devices.Enumeration;

namespace TrayCharge.Devices.Windows;

/// <summary>
/// Reads battery state from vendor-protocol peripherals over raw HID. Windows exposes no battery
/// for these devices, so each protocol in <see cref="VendorProtocols.All"/> is queried directly
/// with strictly read-only requests.
///
/// This class only enumerates HID collections; matching, conversations, caching and back-off live
/// in the platform-neutral <see cref="VendorHidScanner"/>, and the Win32 calls in
/// <see cref="WindowsHidChannel"/>. Paths are resolved again on every poll because they become
/// invalid after re-enumeration or resume.
/// </summary>
public sealed class VendorHidBatteryProvider : IDeviceProvider
{
    /// <summary>GUID_DEVINTERFACE_HID.</summary>
    private const string HidInterfaceSelector =
        "System.Devices.InterfaceClassGuid:=\"{4D1E55B2-F16F-11CF-88CB-001111000030}\" AND " +
        "System.Devices.InterfaceEnabled:=System.StructuredQueryType.Boolean#True";

    private readonly DiagnosticsLog _log;
    private readonly VendorHidScanner _scanner;

    public string Name => "VendorHid";
    public bool IsSupported => OperatingSystem.IsWindows();

#pragma warning disable CS0067
    public event Action? HotplugHint;
#pragma warning restore CS0067

    public VendorHidBatteryProvider(DiagnosticsLog log)
    {
        _log = log;
        _scanner = new VendorHidScanner(VendorProtocols.All, log);
    }

    public async Task<IReadOnlyList<Device>> PollAsync(CancellationToken ct)
    {
        if (!IsSupported) return [];

        var collections = new List<IHidCollection>();
        try
        {
            foreach (var info in await DeviceInformation.FindAllAsync(HidInterfaceSelector).AsTask(ct).ConfigureAwait(false))
            {
                if (HidInterfacePath.TryParse(info.Id, out var vid, out var pid))
                    collections.Add(new WindowsHidCollection(info.Id, vid, pid));
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _log.Warn(Name, $"HID enumeration failed: {ex.Message}");
            return [];
        }

        // The conversations block, so they stay off the caller's thread.
        return await Task.Run(() => _scanner.Scan(collections, ct), ct).ConfigureAwait(false);
    }

    public void Reset() => _scanner.Reset();
}
