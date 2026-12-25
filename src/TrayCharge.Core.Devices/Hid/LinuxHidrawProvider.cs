using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace TrayCharge.Core.Devices.Hid;

/// <summary>
/// Reads vendor-protocol receivers through /dev/hidraw*. Brands the kernel already reports as
/// power supplies (Logitech, PlayStation, Switch Pro) are left to UPower and sysfs.
/// Needs read/write access to the nodes: see packaging/linux/70-traycharge.rules.
/// </summary>
public sealed class LinuxHidrawProvider : IDeviceProvider
{
    private const string SysClass = "/sys/class/hidraw";

    /// <summary>The protocols the mainline kernel has no battery driver for.</summary>
    public static readonly IReadOnlyList<IVendorBatteryProtocol> Protocols = VendorProtocols.All
        .Where(p => p is not (LogitechHidppVendorProtocol or PlayStationVendorProtocol or SwitchProVendorProtocol))
        .ToArray();

    private readonly DiagnosticsLog? _log;
    private readonly VendorHidScanner _scanner;
    private readonly HashSet<string> _deniedLogged = new(StringComparer.Ordinal);

    public string Name => "VendorHidraw";
    public bool IsSupported => OperatingSystem.IsLinux() && Directory.Exists(SysClass);
#pragma warning disable CS0067
    public event Action? HotplugHint;
#pragma warning restore CS0067

    public LinuxHidrawProvider(DiagnosticsLog? log = null)
    {
        _log = log;
        _scanner = new VendorHidScanner(Protocols, log);
    }

    public Task<IReadOnlyList<Device>> PollAsync(CancellationToken ct)
        => !OperatingSystem.IsLinux()
            ? Task.FromResult<IReadOnlyList<Device>>([])
            : Task.Run(() => OperatingSystem.IsLinux() ? _scanner.Scan(Enumerate(), ct) : [], ct);

    public void Reset() => _scanner.Reset();

    [SupportedOSPlatform("linux")]
    private List<IHidCollection> Enumerate()
    {
        var found = new List<IHidCollection>();
        foreach (var dir in Directory.EnumerateDirectories(SysClass))
        {
            try
            {
                if (!TryParseUevent(File.ReadAllText(Path.Combine(dir, "device", "uevent")), out var vid, out var pid, out var name) ||
                    !Protocols.Any(p => VendorHidScanner.Handles(p, vid, pid)))
                    continue;
                var node = "/dev/" + Path.GetFileName(dir);
                foreach (var c in HidReportDescriptor.Parse(File.ReadAllBytes(Path.Combine(dir, "device", "report_descriptor"))))
                    found.Add(new Collection(this, node, vid, pid, name, c));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The device went away between listing and reading.
            }
        }
        return found;
    }

    /// <summary>Parses HID_ID=BUS:VENDOR:PRODUCT (zero-padded hex) and HID_NAME from a hid device's uevent file.</summary>
    internal static bool TryParseUevent(string text, out string vid, out string pid, out string? name)
    {
        vid = pid = "";
        name = null;
        foreach (var line in text.Split('\n'))
        {
            if (line.StartsWith("HID_NAME=", StringComparison.Ordinal))
            {
                name = MacNativeParsing.SanitizeDeviceName(line["HID_NAME=".Length..]);
            }
            else if (line.StartsWith("HID_ID=", StringComparison.Ordinal))
            {
                var parts = line["HID_ID=".Length..].Trim().Split(':');
                if (parts.Length != 3 ||
                    !uint.TryParse(parts[1], System.Globalization.NumberStyles.HexNumber, null, out var v) ||
                    !uint.TryParse(parts[2], System.Globalization.NumberStyles.HexNumber, null, out var p))
                    return false;
                vid = v.ToString("x4");
                pid = p.ToString("x4");
            }
        }
        return vid.Length > 0;
    }

    private void LogDenied(string node, string? name)
    {
        if (_deniedLogged.Add(node))
            _log?.Warn(Name, $"No permission to open {node} ({name}). Install the udev rule 70-traycharge.rules to read its battery.");
    }

    private sealed class Collection(LinuxHidrawProvider owner, string node, string vid, string pid, string? name, HidDescriptorCollection descriptor) : IHidCollection
    {
        public string Id { get; } = $"{node}#{descriptor.Index}";
        public string Vid => vid;
        public string Pid => pid;

        public IHidChannel? Open()
        {
            var fd = Native.Open(node, Native.ReadWrite | Native.NonBlock | Native.CloseOnExec);
            if (fd >= 0) return new Channel(new SafeFileHandle(fd, ownsHandle: true), name, descriptor);
            if (Marshal.GetLastPInvokeError() is Native.PermissionDenied or Native.NotPermitted) owner.LogDenied(node, name);
            return null;
        }
    }

    private sealed class Channel(SafeFileHandle handle, string? name, HidDescriptorCollection descriptor) : IHidChannel
    {
        public HidCollectionCaps Caps => descriptor.Caps;
        public string? ProductName => name;

        public bool Write(byte[] report) => Native.Write(handle, report, (nuint)report.Length) == report.Length;

        public byte[]? Read(int timeoutMs)
        {
            var deadline = Environment.TickCount64 + timeoutMs;
            var buffer = new byte[4096];
            while (true)
            {
                var left = (int)(deadline - Environment.TickCount64);
                if (left <= 0) return null;
                var poll = new Native.PollFd { Fd = (int)handle.DangerousGetHandle(), Events = Native.PollIn };
                if (Native.Poll(ref poll, 1, left) <= 0 || (poll.Revents & Native.PollIn) == 0) return null;
                var read = (int)Native.Read(handle, buffer, (nuint)buffer.Length);
                if (read <= 0) return null;

                // hidraw delivers every report of the interface; keep the ones of this collection.
                var ids = descriptor.InputReportIds;
                if (ids.Contains(0) || ids.Contains(buffer[0])) return buffer[..read];
            }
        }

        public bool SetFeature(byte[] report)
            => Native.Ioctl(handle, Native.FeatureRequest(0x06, report.Length), report) >= 0;

        public byte[]? GetFeature(byte reportId, int length)
        {
            var buffer = new byte[length];
            buffer[0] = reportId;
            return Native.Ioctl(handle, Native.FeatureRequest(0x07, length), buffer) > 0 ? buffer : null;
        }

        public void Dispose() => handle.Dispose();
    }

    internal static class Native
    {
        internal const int ReadWrite = 0x2, NonBlock = 0x800, CloseOnExec = 0x80000;
        internal const int NotPermitted = 1, PermissionDenied = 13;
        internal const short PollIn = 1;

        [StructLayout(LayoutKind.Sequential)]
        internal struct PollFd
        {
            public int Fd;
            public short Events;
            public short Revents;
        }

        /// <summary>HIDIOCSFEATURE / HIDIOCGFEATURE from linux/hidraw.h: _IOC(READ|WRITE, 'H', nr, len).</summary>
        internal static nuint FeatureRequest(int nr, int length) => (3u << 30) | ((uint)length << 16) | ((uint)'H' << 8) | (uint)nr;

        [DllImport("libc", EntryPoint = "open", SetLastError = true)]
        internal static extern int Open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);

        [DllImport("libc", EntryPoint = "read", SetLastError = true)]
        internal static extern nint Read(SafeFileHandle fd, [Out] byte[] buffer, nuint count);

        [DllImport("libc", EntryPoint = "write", SetLastError = true)]
        internal static extern nint Write(SafeFileHandle fd, byte[] buffer, nuint count);

        [DllImport("libc", EntryPoint = "poll", SetLastError = true)]
        internal static extern int Poll(ref PollFd fds, nuint count, int timeout);

        [DllImport("libc", EntryPoint = "ioctl", SetLastError = true)]
        internal static extern int Ioctl(SafeFileHandle fd, nuint request, [In, Out] byte[] data);
    }
}
