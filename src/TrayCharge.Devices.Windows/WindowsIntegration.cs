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

/// <summary>Receives Explorer's TaskbarCreated broadcast so the app can register its tray icons again.</summary>
public sealed class WindowsShellWatcher : IDisposable
{
    private const uint WmNcDestroy = 0x0082;
    private const uint WsPopup = 0x80000000;
    private static readonly IntPtr HwndBroadcast = new(0xffff);

    private readonly string _className = $"TrayChargeShellWatcher_{Guid.NewGuid():N}";
    private readonly WndProcDelegate _wndProc;
    private ushort _classAtom;
    private IntPtr _window;
    private uint _taskbarCreatedMessage;
    private bool _disposed;

    public event Action? ShellRestarted;

    public WindowsShellWatcher()
    {
        _wndProc = WindowProc;
        _taskbarCreatedMessage = RegisterWindowMessage("TaskbarCreated");
        if (_taskbarCreatedMessage == 0)
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "Could not register the TaskbarCreated message.");

        var windowClass = new WndClassEx
        {
            Size = (uint)Marshal.SizeOf<WndClassEx>(),
            WindowProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            Instance = GetModuleHandle(null),
            ClassName = _className
        };

        _classAtom = RegisterClassEx(ref windowClass);
        if (_classAtom == 0)
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "Could not register the tray recovery window class.");

        // A hidden top-level window receives Explorer's HWND_BROADCAST message.
        _window = CreateWindowEx(0, _className, "TrayCharge shell recovery", WsPopup,
            0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, windowClass.Instance, IntPtr.Zero);
        if (_window == IntPtr.Zero)
        {
            var error = Marshal.GetLastWin32Error();
            UnregisterClass(_className, windowClass.Instance);
            _classAtom = 0;
            throw new System.ComponentModel.Win32Exception(error, "Could not create the tray recovery window.");
        }
    }

    private IntPtr WindowProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (message == _taskbarCreatedMessage)
            ShellRestarted?.Invoke();

        if (message == WmNcDestroy)
            _window = IntPtr.Zero;

        return DefWindowProc(hwnd, message, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        var instance = GetModuleHandle(null);
        if (_window != IntPtr.Zero)
        {
            DestroyWindow(_window);
            _window = IntPtr.Zero;
        }
        if (_classAtom != 0)
        {
            UnregisterClass(_className, instance);
            _classAtom = 0;
        }
        GC.KeepAlive(_wndProc);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClassEx
    {
        public uint Size;
        public uint Style;
        public IntPtr WindowProc;
        public int ClassExtra;
        public int WindowExtra;
        public IntPtr Instance;
        public IntPtr Icon;
        public IntPtr Cursor;
        public IntPtr Background;
        public string? MenuName;
        public string ClassName;
        public IntPtr SmallIcon;
    }

    private delegate IntPtr WndProcDelegate(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassEx(ref WndClassEx windowClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(uint exStyle, string className, string windowName, uint style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterClass(string className, IntPtr instance);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint RegisterWindowMessage(string message);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? moduleName);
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
                var command = GetLaunchCommand();
                if (!string.IsNullOrWhiteSpace(command))
                    key.SetValue(ValueName, command);
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }
        }
        catch { }
    }

    /// <summary>
    /// Rewrites the Run entry when it points at an executable that no longer exists
    /// (app moved, reinstalled elsewhere, or uninstalled-then-reinstalled). Entries
    /// that still resolve are left untouched so dev runs never clobber an installed
    /// login entry.
    /// </summary>
    public static void RepairIfStale()
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            if (key?.GetValue(ValueName) is not string existing) return;
            var exe = ExtractExePath(existing);
            if (!string.IsNullOrWhiteSpace(exe) && System.IO.File.Exists(exe)) return;
            SetEnabled(true);
        }
        catch { }
    }

    /// <summary>
    /// Builds the Run-key command for the current process. Mirrors StartupManager's
    /// dotnet-host fallback so development runs (`dotnet TrayCharge.App.dll`)
    /// register the host plus assembly instead of a bare dotnet.exe.
    /// </summary>
    private static string GetLaunchCommand()
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe)) return string.Empty;
        if (Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            var assembly = System.Reflection.Assembly.GetEntryAssembly()?.Location;
            if (string.IsNullOrWhiteSpace(assembly)) return string.Empty;
            return $"\"{exe}\" \"{assembly}\" --minimized";
        }
        return $"\"{exe}\" --minimized";
    }

    /// <summary>Extracts the executable path from a Run-key command line ("path" args or path args).</summary>
    private static string? ExtractExePath(string command)
    {
        var trimmed = command.TrimStart();
        if (trimmed.StartsWith('"'))
        {
            var end = trimmed.IndexOf('"', 1);
            return end > 1 ? trimmed[1..end] : null;
        }
        var space = trimmed.IndexOf(' ');
        return space > 0 ? trimmed[..space] : trimmed;
    }
}
