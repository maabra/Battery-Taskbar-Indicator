using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using TrayCharge.Core.Devices;
using Windows.Devices.Enumeration;

namespace TrayCharge.Devices.Windows;

/// <summary>
/// Reads battery state from ATK / VXE 2.4 GHz receivers over raw HID (VID 0x373B).
/// Windows exposes no battery for these dongles, so the vendor protocol is queried
/// directly (see <see cref="VxeProtocol"/> for the reverse-engineered details and
/// credits). Strictly read-only battery queries; report ID 0x08 is the only ID
/// ever written, per the vendor-protocol safety rule.
///
/// Two collection profiles are recognized by their HID capabilities:
///   A: usage page 0xFF02, 17-byte in/out reports (e.g. PID_1085 "-1k dongle")
///   B: usage page 0xFF05, 64-byte in/out reports  (e.g. PID_1216 NANO receiver)
///
/// A sleeping mouse may not answer; the last good reading is then served from a
/// short-lived cache so the tray icon does not flicker, and the interface path is
/// re-resolved every poll (paths are invalid after re-enumeration/resume).
/// </summary>
public sealed class VxeRawHidBatteryProvider : IDeviceProvider
{
    // ATK/VXE receiver vendor id; matched inside the HID interface path ("vid_373b").
    private const string VidToken = "vid_373b";

    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint FileShareRead = 1;
    private const uint FileShareWrite = 2;
    private const uint OpenExisting = 3;
    private const uint FileAttributeNormal = 0x80;
    private const uint FileFlagOverlapped = 0x40000000;
    private const int ErrorIoPending = 997;
    private const int ReadTimeoutMs = 800;
    private static readonly TimeSpan CacheGrace = TimeSpan.FromMinutes(10);

    private readonly DiagnosticsLog _log;
    private readonly Dictionary<string, CachedReading> _cache = new(StringComparer.OrdinalIgnoreCase);

    public string Name => "VxeRawHid";
    public bool IsSupported => true;

    public event Action? HotplugHint;

    public VxeRawHidBatteryProvider(DiagnosticsLog log) => _log = log;

    private sealed record CachedReading(Device Device, DateTimeOffset At);

    public async Task<IReadOnlyList<Device>> PollAsync(CancellationToken ct)
    {
        var results = new List<Device>();
        var now = DateTimeOffset.UtcNow;

        List<DeviceInformation> infos;
        try
        {
            var found = await DeviceInformation.FindAllAsync(
                "System.Devices.InterfaceClassGuid:=\"{4d1e55b2-f16f-11cf-8ece-00a0c91fbc5c}\"")
                .AsTask(ct)
                .ConfigureAwait(false);
            infos = found.ToList();
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _log.Warn(Name, $"HID enumeration failed: {ex.Message}");
            return results;
        }

        var servedPids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var info in infos)
        {
            ct.ThrowIfCancellationRequested();
            var path = info.Id;
            if (!path.Contains(VidToken, StringComparison.OrdinalIgnoreCase)) continue;

            var pid = ExtractPid(path);
            if (pid is null) continue;
            var pidKey = $"373b:{pid}";
            if (servedPids.Contains(pidKey)) continue; // one device per receiver

            Device? device = null;
            try
            {
                device = await Task.Run(() => ProbeCollection(path), ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                _log.Info(Name, $"Collection '{info.Name}' not usable: {ex.Message}");
            }

            if (device is not null)
            {
                servedPids.Add(pidKey);
                _cache[pidKey] = new CachedReading(device, now);
                results.Add(device with { IsConnected = true, LastSeen = now });
                continue;
            }

            // No reply (mouse asleep / receiver busy): serve the cached reading
            // within the grace window instead of hiding the device.
            if (_cache.TryGetValue(pidKey, out var cached) && now - cached.At <= CacheGrace)
            {
                servedPids.Add(pidKey);
                results.Add(cached.Device with { IsConnected = true, LastSeen = now });
            }
            // Otherwise try the next HID collection of the same receiver.
        }

        return results;
    }

    public void Reset()
    {
        lock (_cache) _cache.Clear();
    }

    private static string? ExtractPid(string interfacePath)
    {
        var idx = interfacePath.IndexOf("pid_", StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return null;
        var start = idx + 4;
        var end = start;
        while (end < interfacePath.Length && char.IsAsciiHexDigit(interfacePath[end])) end++;
        return end > start ? interfacePath[start..end] : null;
    }

    private Device? ProbeCollection(string interfacePath)
    {
        using var handle = CreateFile(
            interfacePath,
            GenericRead | GenericWrite,
            FileShareRead | FileShareWrite,
            IntPtr.Zero,
            OpenExisting,
            FileAttributeNormal | FileFlagOverlapped,
            IntPtr.Zero);

        if (handle.IsInvalid) return null;

        if (!HidD_GetPreparsedData(handle, out var preparsed) || preparsed == IntPtr.Zero)
            return null;

        try
        {
            if (HidP_GetCaps(preparsed, out var caps) != 0) return null;

            if (caps.UsagePage == VxeProtocol.UsagePageA &&
                caps.InputReportByteLength == VxeProtocol.ReportLengthA &&
                caps.OutputReportByteLength == VxeProtocol.ReportLengthA)
            {
                return TransactProtocolA(handle, interfacePath);
            }

            if (caps.UsagePage == VxeProtocol.UsagePageB &&
                caps.InputReportByteLength == VxeProtocol.ReportLengthB &&
                caps.OutputReportByteLength == VxeProtocol.ReportLengthB)
            {
                return TransactProtocolB(handle, interfacePath);
            }

            return null; // not a battery collection (mouse/keyboard/etc.)
        }
        finally
        {
            HidD_FreePreparsedData(preparsed);
        }
    }

    private Device? TransactProtocolA(SafeFileHandle handle, string interfacePath)
    {
        // Prefer the full report (0x04); fall back to the alternate command (0x17)
        // used by some models when the primary one returns nothing plausible.
        foreach (var cmd in new[] { VxeProtocol.CommandFullReport, VxeProtocol.CommandAlternate })
        {
            var response = Transact(handle, VxeProtocol.BuildRequestA(cmd), VxeProtocol.ReportLengthA);
            if (response is null) continue;
            var reading = VxeProtocol.ParseResponseA(response, cmd);
            if (reading is not { IsSane: true }) continue;

            var pid = ExtractPid(interfacePath) ?? "0000";
            var name = ReadProductString(handle) ?? $"VXE Wireless Mouse ({pid.ToUpperInvariant()})";
            return new Device
            {
                Id = DeviceFingerprint.Compute(DeviceCategory.Mouse, "373b", pid, name),
                Name = name,
                Category = DeviceFingerprint.GuessCategory(name),
                BatteryPct = reading.Percent,
                ChargingState = reading.Charging ? ChargingState.Charging : ChargingState.Discharging,
                ConnectionType = ConnectionType.HidWireless24Ghz,
                VoltageMv = reading.VoltageMv,
                Source = Name
            };
        }
        return null;
    }

    private Device? TransactProtocolB(SafeFileHandle handle, string interfacePath)
    {
        var response = Transact(handle, VxeProtocol.BuildRequestB(), VxeProtocol.ReportLengthB);
        if (response is null) return null;
        var percent = VxeProtocol.ParseResponseB(response);
        if (percent is null) return null;

        var pid = ExtractPid(interfacePath) ?? "0000";
        var name = ReadProductString(handle) ?? $"VXE Wireless Mouse ({pid.ToUpperInvariant()})";
        return new Device
        {
            Id = DeviceFingerprint.Compute(DeviceCategory.Mouse, "373b", pid, name),
            Name = name,
            Category = DeviceFingerprint.GuessCategory(name),
            BatteryPct = percent.Value,
            ChargingState = ChargingState.Unknown,
            ConnectionType = ConnectionType.HidWireless24Ghz,
            Source = Name
        };
    }

    /// <summary>
    /// Overlapped write-then-read transaction with a timeout, so a sleeping mouse
    /// that never replies cannot hang the poll loop. Returns the input report or null.
    /// </summary>
    private static byte[]? Transact(SafeFileHandle handle, byte[] request, int responseLength)
    {
        // Overlapped write (the handle was opened with FILE_FLAG_OVERLAPPED).
        using var writeEvent = new ManualResetEvent(false);
        var writeOv = default(NativeOverlapped);
        writeOv.EventHandle = writeEvent.Handle.DangerousGetHandle();
        if (!WriteFile(handle, request, request.Length, out _, ref writeOv))
        {
            if (Marshal.GetLastWin32Error() != ErrorIoPending) return null;
            if (!writeEvent.Wait(ReadTimeoutMs))
            {
                CancelIoEx(handle, ref writeOv);
                return null;
            }
        }

        // Overlapped read with timeout.
        var buffer = new byte[responseLength];
        using var readEvent = new ManualResetEvent(false);
        var readOv = default(NativeOverlapped);
        readOv.EventHandle = readEvent.Handle.DangerousGetHandle();
        if (!ReadFile(handle, buffer, buffer.Length, out _, ref readOv))
        {
            if (Marshal.GetLastWin32Error() != ErrorIoPending) return null;
            if (!readEvent.Wait(ReadTimeoutMs))
            {
                CancelIoEx(handle, ref readOv);
                return null;
            }
        }

        if (!GetOverlappedResult(handle, ref readOv, out var read, false)) return null;
        return read > 0 ? buffer.AsSpan(0, read).ToArray() : null;
    }

    private static string? ReadProductString(SafeFileHandle handle)
    {
        var chars = new char[256];
        var pinned = GCHandle.Alloc(chars, GCHandleType.Pinned);
        try
        {
            if (!HidD_GetProductString(handle, pinned.AddrOfPinnedObject(), (uint)(chars.Length * sizeof(char))))
                return null;
            var text = new string(chars).Trim('\0').Trim();
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
        catch
        {
            return null;
        }
        finally
        {
            pinned.Free();
        }
    }

    /// <summary>Win32 OVERLAPPED — required by the overlapped WriteFile/ReadFile P/Invokes.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeOverlapped
    {
        public IntPtr Internal;
        public IntPtr InternalHigh;
        public IntPtr Offset;
        public IntPtr OffsetHigh;
        public IntPtr EventHandle;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HidCaps
    {
        public uint Usage;
        public ushort UsagePage;
        public ushort InputReportByteLength;
        public ushort OutputReportByteLength;
        public ushort FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes;
        public ushort NumberInputButtonCaps;
        public ushort NumberInputValueCaps;
        public ushort NumberInputDataIndices;
        public ushort NumberOutputButtonCaps;
        public ushort NumberOutputValueCaps;
        public ushort NumberOutputDataIndices;
        public ushort NumberFeatureButtonCaps;
        public ushort NumberFeatureValueCaps;
        public ushort NumberFeatureDataIndices;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(
        string fileName, uint desiredAccess, uint shareMode, IntPtr securityAttributes,
        uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WriteFile(
        SafeFileHandle hFile, byte[] lpBuffer, int nBytes, out int lpBytesWritten, ref NativeOverlapped lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadFile(
        SafeFileHandle hFile, byte[] lpBuffer, int nBytes, out int lpBytesRead, ref NativeOverlapped lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetOverlappedResult(
        SafeFileHandle hFile, ref NativeOverlapped lpOverlapped, out int lpBytesTransferred, bool bWait);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CancelIoEx(SafeFileHandle hFile, ref NativeOverlapped lpOverlapped);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle hidDeviceObject, out IntPtr preparsedData);

    [DllImport("hid.dll")]
    private static extern uint HidP_GetCaps(IntPtr preparsedData, out HidCaps capabilities);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_GetProductString(SafeFileHandle hidDeviceObject, IntPtr productBuffer, uint bufferLength);
}
