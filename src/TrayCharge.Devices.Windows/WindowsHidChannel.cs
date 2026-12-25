using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using TrayCharge.Core.Devices.Hid;

namespace TrayCharge.Devices.Windows;

internal sealed class WindowsHidCollection(string path, string vid, string pid) : IHidCollection
{
    public string Id => path;
    public string Vid => vid;
    public string Pid => pid;
    public IHidChannel? Open() => WindowsHidChannel.Open(path);
}

/// <summary>
/// One open HID collection through hid.dll and overlapped file I/O. Reads and writes are bounded
/// by a timeout so that a sleeping device cannot hang the poll loop.
/// </summary>
internal sealed class WindowsHidChannel : IHidChannel
{
    private const uint GenericRead = 0x80000000, GenericWrite = 0x40000000;
    private const uint ShareReadWrite = 0x3, OpenExisting = 3, FlagOverlapped = 0x40000000;
    private const int ErrorIoPending = 997;
    private const int WriteTimeoutMs = 800;

    private readonly SafeFileHandle _handle;

    public HidCollectionCaps Caps { get; }
    public string? ProductName { get; }

    private WindowsHidChannel(SafeFileHandle handle, HidCollectionCaps caps)
    {
        _handle = handle;
        Caps = caps;
        ProductName = ReadProductName(handle);
    }

    public static WindowsHidChannel? Open(string path)
    {
        var handle = CreateFile(path, GenericRead | GenericWrite, ShareReadWrite, IntPtr.Zero, OpenExisting, FlagOverlapped, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            // Windows keeps mice and keyboards exclusively open. Feature reports still work on a
            // handle opened without read/write access; input and output reports then just fail.
            handle.Dispose();
            handle = CreateFile(path, 0, ShareReadWrite, IntPtr.Zero, OpenExisting, FlagOverlapped, IntPtr.Zero);
        }

        if (!handle.IsInvalid && ReadCaps(handle) is { } caps) return new WindowsHidChannel(handle, caps);
        handle.Dispose();
        return null;
    }

    public bool Write(byte[] report) => Transfer(report, report.Length, WriteTimeoutMs, write: true) is not null;

    public byte[]? Read(int timeoutMs)
    {
        // The HID class driver only completes reads that are at least one full report long.
        if (Caps.InputLength == 0) return null;
        var report = Transfer(null, Caps.InputLength, timeoutMs, write: false);
        // Byte 0 is 0 when the device does not number its reports; parsers expect the payload only.
        return report is { Length: > 1 } && report[0] == 0 ? report[1..] : report;
    }

    public bool SetFeature(byte[] report) => HidD_SetFeature(_handle, report, (uint)report.Length);

    public byte[]? GetFeature(byte reportId, int length)
    {
        var buffer = new byte[length];
        buffer[0] = reportId;
        return HidD_GetFeature(_handle, buffer, (uint)length) ? buffer : null;
    }

    public void Dispose() => _handle.Dispose();

    /// <summary>
    /// One overlapped transfer. The buffer and OVERLAPPED live in unmanaged memory because the
    /// kernel writes to them after the call returned, and they are only freed once the operation
    /// has really ended, also after a cancel.
    /// </summary>
    private byte[]? Transfer(byte[]? data, int length, int timeoutMs, bool write)
    {
        using var done = new ManualResetEvent(false);
        var buffer = Marshal.AllocHGlobal(length);
        var overlapped = Marshal.AllocHGlobal(Marshal.SizeOf<Overlapped>());
        try
        {
            if (data is not null) Marshal.Copy(data, 0, buffer, length);
            Marshal.StructureToPtr(new Overlapped { Event = done.SafeWaitHandle.DangerousGetHandle() }, overlapped, false);

            var started = write
                ? WriteFile(_handle, buffer, length, IntPtr.Zero, overlapped)
                : ReadFile(_handle, buffer, length, IntPtr.Zero, overlapped);
            if (!started)
            {
                if (Marshal.GetLastPInvokeError() != ErrorIoPending) return null;
                if (!done.WaitOne(Math.Max(timeoutMs, 0))) CancelIoEx(_handle, overlapped);
            }

            // Waits for the cancel to finish as well. If the data won the race, it is returned.
            if (!GetOverlappedResult(_handle, overlapped, out var transferred, wait: true) || transferred <= 0) return null;
            var result = new byte[Math.Min(transferred, length)];
            Marshal.Copy(buffer, result, 0, result.Length);
            return result;
        }
        finally
        {
            Marshal.FreeHGlobal(overlapped);
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static HidCollectionCaps? ReadCaps(SafeFileHandle handle)
    {
        if (!HidD_GetPreparsedData(handle, out var preparsed)) return null;
        try
        {
            var native = new byte[HidCollectionCaps.NativeSize];
            return HidP_GetCaps(preparsed, native) == HidCollectionCaps.HidpStatusSuccess
                ? HidCollectionCaps.FromNative(native)
                : null;
        }
        finally
        {
            HidD_FreePreparsedData(preparsed);
        }
    }

    private static string? ReadProductName(SafeFileHandle handle)
    {
        var buffer = new byte[508]; // USB string descriptors hold at most 126 characters
        if (!HidD_GetProductString(handle, buffer, (uint)buffer.Length)) return null;
        var text = System.Text.Encoding.Unicode.GetString(buffer);
        var end = text.IndexOf('\0');
        if (end >= 0) text = text[..end];
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    /// <summary>Win32 OVERLAPPED.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Overlapped
    {
        public IntPtr Internal;
        public IntPtr InternalHigh;
        public uint Offset;
        public uint OffsetHigh;
        public IntPtr Event;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string fileName, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WriteFile(SafeFileHandle file, IntPtr buffer, int length, IntPtr written, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadFile(SafeFileHandle file, IntPtr buffer, int length, IntPtr read, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetOverlappedResult(SafeFileHandle file, IntPtr overlapped, out int transferred, [MarshalAs(UnmanagedType.Bool)] bool wait);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CancelIoEx(SafeFileHandle file, IntPtr overlapped);

    // hid.dll returns the one-byte BOOLEAN, not the four-byte BOOL.
    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle device, out IntPtr preparsedData);

    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

    [DllImport("hid.dll")]
    private static extern int HidP_GetCaps(IntPtr preparsedData, [Out] byte[] capabilities);

    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_SetFeature(SafeFileHandle device, byte[] report, uint length);

    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetFeature(SafeFileHandle device, [In, Out] byte[] report, uint length);

    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetProductString(SafeFileHandle device, [Out] byte[] buffer, uint length);
}
