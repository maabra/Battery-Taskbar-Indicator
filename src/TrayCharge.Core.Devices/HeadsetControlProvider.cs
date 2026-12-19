using System.Diagnostics;
using System.Text.Json;

namespace TrayCharge.Core.Devices;

/// <summary>
/// Optional read-only bridge to HeadsetControl's JSON output. HeadsetControl is
/// installed separately; this provider never sends vendor HID commands itself.
/// </summary>
public sealed class HeadsetControlProvider : IDeviceProvider
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(60);
    private readonly string? _executablePath;
    private readonly DiagnosticsLog? _log;
    private readonly SemaphoreSlim _pollGate = new(1, 1);
    private IReadOnlyList<Device> _cachedDevices = [];
    private DateTimeOffset _cacheExpiresAt = DateTimeOffset.MinValue;

    public string Name => "HeadsetControl";
    public bool IsSupported => _executablePath is not null;

#pragma warning disable CS0067
    public event Action? HotplugHint;
#pragma warning restore CS0067

    public HeadsetControlProvider(DiagnosticsLog? log = null)
    {
        _log = log;
        _executablePath = FindExecutable();
    }

    public async Task<IReadOnlyList<Device>> PollAsync(CancellationToken ct)
    {
        if (_executablePath is null)
            return [];

        await _pollGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var now = DateTimeOffset.UtcNow;
            if (now < _cacheExpiresAt)
                return _cachedDevices.Select(d => d with { LastSeen = now }).ToArray();

            try
            {
                var start = new ProcessStartInfo
                {
                    FileName = _executablePath,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                start.ArgumentList.Add("-b");
                start.ArgumentList.Add("-o");
                start.ArgumentList.Add("json");

                using var process = new Process { StartInfo = start };
                if (!process.Start())
                    return CacheResult([]);

                using var cancellationRegistration = ct.Register(() =>
                {
                    try { process.Kill(entireProcessTree: true); }
                    catch (InvalidOperationException) { }
                    catch (System.ComponentModel.Win32Exception) { }
                });

                var stdoutTask = process.StandardOutput.ReadToEndAsync(ct);
                var stderrTask = process.StandardError.ReadToEndAsync(ct);
                await process.WaitForExitAsync(ct).ConfigureAwait(false);
                var stdout = await stdoutTask.ConfigureAwait(false);
                var stderr = await stderrTask.ConfigureAwait(false);

                if (process.ExitCode != 0)
                {
                    if (!string.IsNullOrWhiteSpace(stderr))
                        _log?.Info(Name, $"HeadsetControl returned {process.ExitCode}: {stderr.Trim()}");
                    return CacheResult([]);
                }

                return CacheResult(ParseOutput(stdout, DateTimeOffset.UtcNow));
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception or JsonException)
            {
                _log?.Warn(Name, $"Could not read headset battery data: {ex.Message}");
                return CacheResult([]);
            }
        }
        finally
        {
            _pollGate.Release();
        }
    }

    public void Reset()
    {
        _cacheExpiresAt = DateTimeOffset.MinValue;
    }

    public static IReadOnlyList<Device> ParseOutput(string json, DateTimeOffset timestamp)
    {
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("devices", out var devices) || devices.ValueKind != JsonValueKind.Array)
            return [];

        var parsed = new List<Device>();
        foreach (var item in devices.EnumerateArray())
        {
            if (!item.TryGetProperty("battery", out var battery) || battery.ValueKind != JsonValueKind.Object)
                continue;

            var status = ReadString(battery, "status");
            var charging = string.Equals(status, "BATTERY_CHARGING", StringComparison.OrdinalIgnoreCase);
            if (!charging && !string.Equals(status, "BATTERY_AVAILABLE", StringComparison.OrdinalIgnoreCase))
                continue;

            int? percentage = ReadPercentage(battery);
            if (percentage is null && !charging)
                continue;

            var name = ReadString(item, "device");
            if (string.IsNullOrWhiteSpace(name))
                name = ReadString(item, "product");
            if (string.IsNullOrWhiteSpace(name))
                name = "Supported gaming headset";

            var vendorId = ReadString(item, "id_vendor");
            var productId = ReadString(item, "id_product");
            parsed.Add(new Device
            {
                Id = DeviceFingerprint.Compute(DeviceCategory.Headset, vendorId, productId, name),
                Name = name,
                Category = DeviceCategory.Headset,
                BatteryPct = percentage,
                ChargingState = charging ? ChargingState.Charging : ChargingState.Discharging,
                ConnectionType = ConnectionType.UsbHid,
                LastSeen = timestamp,
                PollIntervalMs = (int)CacheDuration.TotalMilliseconds,
                IsConnected = true,
                Source = "HeadsetControl"
            });
        }

        return parsed;
    }

    private IReadOnlyList<Device> CacheResult(IReadOnlyList<Device> devices)
    {
        _cachedDevices = devices;
        _cacheExpiresAt = DateTimeOffset.UtcNow + CacheDuration;
        return devices;
    }

    private static int? ReadPercentage(JsonElement battery)
    {
        if (!battery.TryGetProperty("level", out var level) || level.ValueKind != JsonValueKind.Number)
            return null;

        double numeric;
        if (!level.TryGetDouble(out numeric) || numeric is < 0 or > 100)
            return null;

        return (int)Math.Round(numeric, MidpointRounding.AwayFromZero);
    }

    private static string? ReadString(JsonElement element, string propertyName)
        => element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string? FindExecutable()
    {
        var names = OperatingSystem.IsWindows()
            ? new[] { "headsetcontrol.exe", "headsetcontrol" }
            : new[] { "headsetcontrol" };

        foreach (var pathEntry in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
                     .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        foreach (var name in names)
        {
            var candidate = Path.Combine(pathEntry, name);
            if (File.Exists(candidate))
                return candidate;
        }

        IEnumerable<string> commonPaths = OperatingSystem.IsWindows()
            ? [
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "HeadsetControl", "headsetcontrol.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "HeadsetControl", "headsetcontrol.exe")
            ]
            : OperatingSystem.IsMacOS()
                ? ["/opt/homebrew/bin/headsetcontrol", "/usr/local/bin/headsetcontrol"]
                : ["/usr/bin/headsetcontrol", "/usr/local/bin/headsetcontrol"];

        return commonPaths.FirstOrDefault(File.Exists);
    }
}
