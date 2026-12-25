using System.Globalization;
using TrayCharge.Core.Devices;

namespace TrayCharge.Core.Safety;

/// <summary>One recorded battery reading.</summary>
public readonly record struct BatterySample(DateTimeOffset Time, int Pct, ChargingState State);

/// <summary>
/// Append-only CSV of battery readings. A row is written when a device's level or charging
/// state changes, plus a heartbeat every <see cref="HeartbeatInterval"/> so a gap in the file
/// means the device was away rather than unchanged.
/// </summary>
public sealed class BatteryHealthLog
{
    public const long MaxFileBytes = 1_024 * 1_024; // 1 MB
    public static readonly TimeSpan HeartbeatInterval = TimeSpan.FromMinutes(10);
    private const string Header = "timestamp,deviceId,name,batteryPct,chargingState,voltageMv,rssi";

    private readonly string _filePath;
    private readonly Func<DateTimeOffset> _clock;
    private readonly object _lock = new();
    private readonly Dictionary<string, BatterySample> _last = new(StringComparer.Ordinal);

    public BatteryHealthLog(string logsDir, Func<DateTimeOffset>? clock = null)
    {
        _filePath = Path.Combine(logsDir, "battery-health.csv");
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public string FilePath => _filePath;

    /// <summary>Records a reading; returns the stored sample, or null when nothing worth storing changed.</summary>
    public BatterySample? Record(Device device)
    {
        if (!device.IsConnected || !device.BatteryPct.HasValue) return null;
        lock (_lock)
        {
            var sample = new BatterySample(_clock(), device.BatteryPct.Value, device.ChargingState);
            if (_last.TryGetValue(device.Id, out var last) &&
                last.Pct == sample.Pct && last.State == sample.State &&
                sample.Time - last.Time < HeartbeatInterval)
                return null;

            _last[device.Id] = sample;
            try
            {
                var dir = Path.GetDirectoryName(_filePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                if (File.Exists(_filePath) && new FileInfo(_filePath).Length >= MaxFileBytes)
                    File.Move(_filePath, _filePath + ".1", overwrite: true);

                var writeHeader = !File.Exists(_filePath);
                using var sw = File.AppendText(_filePath);
                if (writeHeader) sw.WriteLine(Header);
                sw.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"{sample.Time:O},{device.Id},{CleanName(device.Name)},{sample.Pct},{sample.State},{device.VoltageMv},{device.Rssi}"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // History is best-effort and must never interrupt monitoring.
            }

            return sample;
        }
    }

    /// <summary>Reads stored samples newer than <paramref name="since"/>, oldest first, keyed by device id.</summary>
    public Dictionary<string, List<BatterySample>> Load(DateTimeOffset since)
    {
        var result = new Dictionary<string, List<BatterySample>>(StringComparer.Ordinal);
        lock (_lock)
        {
            foreach (var path in new[] { _filePath + ".1", _filePath })
            {
                try
                {
                    if (!File.Exists(path)) continue;
                    foreach (var line in File.ReadLines(path))
                    {
                        if (!TryParse(line, out var id, out var sample) || sample.Time < since) continue;
                        if (!result.TryGetValue(id, out var list)) result[id] = list = new();
                        list.Add(sample);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Skip an unreadable file; estimates simply start from scratch.
                }
            }
        }
        return result;
    }

    internal static bool TryParse(string line, out string deviceId, out BatterySample sample)
    {
        deviceId = "";
        sample = default;
        var parts = line.Split(',');
        if (parts.Length < 5 || parts[1].Length == 0) return false;
        if (!DateTimeOffset.TryParse(parts[0], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var time) ||
            !int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var pct) || pct is < 0 or > 100 ||
            !Enum.TryParse<ChargingState>(parts[4], out var state))
            return false;
        deviceId = parts[1];
        sample = new BatterySample(time, pct, state);
        return true;
    }

    // Device names come from firmware: keep them from breaking the row or being run as a spreadsheet formula.
    private static string CleanName(string name)
    {
        var clean = new string(name.Select(c => c is ',' or '"' || char.IsControl(c) ? ' ' : c).ToArray()).Trim();
        return clean.Length > 0 && clean[0] is '=' or '+' or '-' or '@' ? "'" + clean : clean;
    }
}
