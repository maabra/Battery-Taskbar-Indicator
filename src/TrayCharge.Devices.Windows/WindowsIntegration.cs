using System.Runtime.InteropServices;
using Microsoft.Win32;
using Windows.Devices.Enumeration;

namespace TrayCharge.Devices.Windows;

public sealed class WindowsDeviceWatcher : IDisposable
{
    private DeviceWatcher? _btWatcher;
    private DeviceWatcher? _hidWatcher;
    private bool _disposed;

    public event Action? DeviceChanged;
    public event Action? SystemResumed;

    public void Start()
    {
        try
        {
            // Bluetooth & HID device interfaces
            _btWatcher = DeviceInformation.CreateWatcher(
                "System.Devices.InterfaceClassGuid:=\"{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}\"");
            _btWatcher.Added += (_, _) => DeviceChanged?.Invoke();
            _btWatcher.Removed += (_, _) => DeviceChanged?.Invoke();
            _btWatcher.Start();

            _hidWatcher = DeviceInformation.CreateWatcher(
                "System.Devices.InterfaceClassGuid:=\"{4d1e55b2-f16f-11cf-88cb-001111000030}\"");
            _hidWatcher.Added += (_, _) => DeviceChanged?.Invoke();
            _hidWatcher.Removed += (_, _) => DeviceChanged?.Invoke();
            _hidWatcher.Start();
        }
        catch
        {
            // Best-effort hotplug watching.
        }

        try
        {
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
        }
        catch { }
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
            SystemResumed?.Invoke();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _btWatcher?.Stop(); } catch { }
        try { _hidWatcher?.Stop(); } catch { }
        try { SystemEvents.PowerModeChanged -= OnPowerModeChanged; } catch { }
    }
}

public static class WindowsContextProbe
{
    private const int QUNS_BUSY = 2;
    private const int QUNS_RUNNING_D3D_FULL_SCREEN = 3;
    private const int QUNS_PRESENTATION_MODE = 4;

    public static bool IsFullscreenActive()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            if (SHQueryUserNotificationState(out var state) == 0)
                return state is QUNS_BUSY or QUNS_RUNNING_D3D_FULL_SCREEN or QUNS_PRESENTATION_MODE;
        }
        catch { }
        return false;
    }

    public static bool IsForegroundMaximized()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            var hwnd = GetForegroundWindow();
            return hwnd != IntPtr.Zero && IsZoomed(hwnd);
        }
        catch { }
        return false;
    }

    public static bool IsBatterySaverOn() => WindowsSystemBatteryProvider.IsBatterySaverOn();

    public static void PlayAlertBeep()
    {
        if (!OperatingSystem.IsWindows()) return;
        try { MessageBeep(0x00000030); /* MB_ICONEXCLAMATION */ } catch { }
    }

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int pquns);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsZoomed(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MessageBeep(uint uType);
}

public static class WindowsStartup
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "TrayCharge";

    public static bool IsEnabled()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(ValueName) is string s && !string.IsNullOrWhiteSpace(s);
        }
        catch { return false; }
    }

    public static void SetEnabled(bool enabled)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key is null) return;
            if (enabled)
            {
                var exe = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exe))
                    key.SetValue(ValueName, $"\"{exe}\" --minimized");
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }
        }
        catch { }
    }
}
