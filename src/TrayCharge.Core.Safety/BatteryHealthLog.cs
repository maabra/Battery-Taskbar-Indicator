using TrayCharge.Core.Devices;

namespace TrayCharge.Core.Safety;

public sealed class BatteryHealthLog
{
    public const long MaxFileBytes = 1_024 * 1_024; // 1 MB

    private readonly string _filePath;
    private readonly object _lock = new();

    public BatteryHealthLog(string logsDir)
    {
        _filePath = Path.Combine(logsDir, "battery-health.csv");
    }

    public void Record(Device device)
    {
        if (!device.IsConnected || !device.BatteryPct.HasValue) return;
        lock (_lock)
        {
            try
            {
                var dir = Path.GetDirectoryName(_filePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                if (File.Exists(_filePath) && new FileInfo(_filePath).Length >= MaxFileBytes)
                {
                    var rolled = _filePath + ".1";
                    File.Move(_filePath, rolled, overwrite: true);
                }

                var writeHeader = !File.Exists(_filePath);
                using var sw = File.AppendText(_filePath);
                if (writeHeader)
                    sw.WriteLine("timestamp,deviceId,name,batteryPct,chargingState,voltageMv,rssi");

                var safeName = device.Name.Replace(",", " ");
                sw.WriteLine($"{DateTimeOffset.UtcNow:O},{device.Id},{safeName},{device.BatteryPct},{device.ChargingState},{device.VoltageMv},{device.Rssi}");
            }
            catch { }
        }
    }
}
