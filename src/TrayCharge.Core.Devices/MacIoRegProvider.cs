using System.Diagnostics;
using System.Text.RegularExpressions;

namespace TrayCharge.Core.Devices;

/// <summary>
/// macOS IORegistry / pmset battery scanner (implemented, untested on macOS).
/// TODO(M6): Add CoreBluetooth and GameController framework providers.
/// </summary>
public sealed partial class MacIoRegProvider : IDeviceProvider
{
    public string Name => "MacIoReg";
    public bool IsSupported => OperatingSystem.IsMacOS();

#pragma warning disable CS0067
    public event Action? HotplugHint;
#pragma warning restore CS0067

    [GeneratedRegex(@"""Product""\s*=\s*""([^""]+)""")]
    private static partial Regex ProductRegex();

    [GeneratedRegex(@"""BatteryPercent""\s*=\s*(\d+)")]
    private static partial Regex BatteryPercentRegex();

    [GeneratedRegex(@"(\d+)%;\s*(charging|discharging|charged|AC attached)", RegexOptions.IgnoreCase)]
    private static partial Regex PmsetRegex();

    public async Task<IReadOnlyList<Device>> PollAsync(CancellationToken ct)
    {
        var results = new List<Device>();
        if (!IsSupported) return results;

        var now = DateTimeOffset.UtcNow;

        // Peripherals via ioreg
        var ioText = await RunCommandAsync("ioreg", ct, "-r", "-l", "-k", "BatteryPercent").ConfigureAwait(false);
        if (!string.IsNullOrEmpty(ioText))
            results.AddRange(ParseIoRegOutput(ioText, now));

        // System battery via pmset
        var pmText = await RunCommandAsync("pmset", ct, "-g", "batt").ConfigureAwait(false);
        if (!string.IsNullOrEmpty(pmText))
        {
            var battery = ParsePmsetOutput(pmText, now);
            if (battery is not null)
            {
                results.Add(battery);
            }
        }

        return results;
    }

    public void Reset() { }

    internal static IReadOnlyList<Device> ParseIoRegOutput(string output, DateTimeOffset now)
    {
        var devices = new Dictionary<string, Device>(StringComparer.Ordinal);
        string? name = null;
        int? percentage = null;

        void Flush()
        {
            if (percentage is not int pct) return;
            var deviceName = string.IsNullOrWhiteSpace(name) ? "Peripheral" : name;
            var category = DeviceFingerprint.GuessCategory(deviceName);
            var id = DeviceFingerprint.Compute(category, "apple", null, deviceName);
            devices[id] = new Device
            {
                Id = id,
                Name = deviceName,
                Category = category,
                BatteryPct = Math.Clamp(pct, 0, 100),
                ChargingState = ChargingState.Unknown,
                ConnectionType = ConnectionType.Bluetooth,
                LastSeen = now,
                IsConnected = true,
                Source = "MacIoReg"
            };
        }

        foreach (var line in output.Split('\n'))
        {
            // ioreg prints each registry object on its own tree row. Its properties
            // may appear in any order, so collect Product and BatteryPercent together.
            if (line.Contains("+-o ", StringComparison.Ordinal))
            {
                Flush();
                name = null;
                percentage = null;
            }

            var product = ProductRegex().Match(line);
            if (product.Success) name = product.Groups[1].Value;

            var battery = BatteryPercentRegex().Match(line);
            if (battery.Success && int.TryParse(battery.Groups[1].Value, out var parsed))
                percentage = parsed;
        }

        Flush();
        return devices.Values.ToArray();
    }

    internal static Device? ParsePmsetOutput(string output, DateTimeOffset now)
    {
        var match = PmsetRegex().Match(output);
        if (!match.Success || !int.TryParse(match.Groups[1].Value, out var pct)) return null;

        var state = match.Groups[2].Value.ToLowerInvariant() switch
        {
            "charging" => ChargingState.Charging,
            "charged" => ChargingState.Full,
            "discharging" => ChargingState.Discharging,
            _ => ChargingState.Unknown
        };
        return new Device
        {
            Id = DeviceFingerprint.Compute(DeviceCategory.Laptop, "system", "host", "Internal Battery"),
            Name = "Internal Battery",
            Category = DeviceCategory.Laptop,
            BatteryPct = Math.Clamp(pct, 0, 100),
            ChargingState = state,
            ConnectionType = ConnectionType.System,
            LastSeen = now,
            IsConnected = true,
            Source = "MacIoReg"
        };
    }

    private static async Task<string?> RunCommandAsync(string exe, CancellationToken ct, params string[] args)
    {
        using var proc = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = exe,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            }
        };
        foreach (var arg in args)
            proc.StartInfo.ArgumentList.Add(arg);

        try
        {
            if (!proc.Start()) return null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }

        var outputTask = proc.StandardOutput.ReadToEndAsync(ct);
        var errorTask = proc.StandardError.ReadToEndAsync(ct);
        try
        {
            await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            throw;
        }

        var output = await outputTask.ConfigureAwait(false);
        _ = await errorTask.ConfigureAwait(false);
        return proc.ExitCode == 0 ? output : null;
    }
}
