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
        {
            string? currentProduct = null;
            foreach (var line in ioText.Split('\n'))
            {
                var p = ProductRegex().Match(line);
                if (p.Success) currentProduct = p.Groups[1].Value;

                var b = BatteryPercentRegex().Match(line);
                if (b.Success && int.TryParse(b.Groups[1].Value, out var pct))
                {
                    var name = currentProduct ?? "Peripheral";
                    var cat = DeviceFingerprint.GuessCategory(name);
                    results.Add(new Device
                    {
                        Id = DeviceFingerprint.Compute(cat, "apple", null, name),
                        Name = name,
                        Category = cat,
                        BatteryPct = Math.Clamp(pct, 0, 100),
                        ChargingState = ChargingState.Unknown,
                        ConnectionType = ConnectionType.Bluetooth,
                        LastSeen = now,
                        IsConnected = true,
                        Source = Name
                    });
                    currentProduct = null;
                }
            }
        }

        // System battery via pmset
        var pmText = await RunCommandAsync("pmset", ct, "-g", "batt").ConfigureAwait(false);
        if (!string.IsNullOrEmpty(pmText))
        {
            var m = PmsetRegex().Match(pmText);
            if (m.Success && int.TryParse(m.Groups[1].Value, out var pct))
            {
                var state = m.Groups[2].Value.ToLowerInvariant() switch
                {
                    "charging" => ChargingState.Charging,
                    "charged" => ChargingState.Full,
                    "discharging" => ChargingState.Discharging,
                    _ => ChargingState.Unknown
                };
                results.Add(new Device
                {
                    Id = DeviceFingerprint.Compute(DeviceCategory.Laptop, "system", "host", "Internal Battery"),
                    Name = "Internal Battery",
                    Category = DeviceCategory.Laptop,
                    BatteryPct = Math.Clamp(pct, 0, 100),
                    ChargingState = state,
                    ConnectionType = ConnectionType.System,
                    LastSeen = now,
                    IsConnected = true,
                    Source = Name
                });
            }
        }

        return results;
    }

    public void Reset() { }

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
