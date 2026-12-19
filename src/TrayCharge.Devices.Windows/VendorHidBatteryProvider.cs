using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using TrayCharge.Core.Devices;
using Windows.Devices.Enumeration;

namespace TrayCharge.Devices.Windows;

/// <summary>
/// Reads battery state from vendor-protocol peripherals over raw HID: ATK/VXE 2.4 GHz
/// receivers (VID 0x373B) and Flydigi pads in DirectInput mode (VID 0x04B4, PID 0x2412).
/// Windows exposes no battery for these devices, so each protocol in <see cref="Protocols"/>
/// is queried directly with strictly read-only battery requests (see the protocol files
/// for the reverse-engineered details and credits).
///
/// Adding a new brand = adding one IVendorBatteryProtocol entry in Core.Devices; this
/// harness (enumeration, collection matching, overlapped I/O, per-PID dedup, cache +
/// grace window) is shared by all of them.
///
/// A sleeping device may not answer; the last good reading is then served from a
/// short-lived cache so the tray icon does not flicker, and the interface path is
/// re-resolved every poll (paths are invalid after re-enumeration/resume).
/// </summary>
public sealed class VendorHidBatteryProvider : IDeviceProvider
{
    private static readonly IReadOnlyList<IVendorBatteryProtocol> Protocols =
    [
        new VxeVendorProtocol(),
        new FlydigiVendorProtocol(),
    ];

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

    public string Name => "VendorHid";
    public bool IsSupported => true;

    public event Action? HotplugHint;

    public VendorHidBatteryProvider(DiagnosticsLog log) => _log = log;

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

        var servedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var info in infos)
        {
            ct.ThrowIfCancellationRequested();
            var path = info.Id;
            var vid = ExtractToken(path, "vid_");
            var pid = ExtractToken(path, "pid_");
            if (vid is null || pid is null) continue;

            foreach (var protocol in Protocols)
            {
                if (!vid.Equals(protocol.VidToken, StringComparison.OrdinalIgnoreCase)) continue;
                if (protocol.Pids is { } pids && !pids.Contains(pid)) continue;

                var key = $"{vid}:{pid}";
                if (servedKeys.Contains(key)) continue; // one device per receiver/pad

                Device? device = null;
                try
                {
                    device = await Task.Run(() => ProbeCollection(path, protocol), ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    _log.Info(Name, $"Collection '{info.Name}' not usable: {ex.Message}");
                }

                if (device is not null)
                {
                    servedKeys.Add(key);
                    _cache[key] = new CachedReading(device, now);
                    results.Add(device with { IsConnected = true, LastSeen = now });
                    break;
                }

                // No reply (device asleep / busy): serve the cached reading within the
                // grace window instead of hiding the device; otherwise try the next
                // HID collection of the same receiver.
                if (_cache.TryGetValue(key, out var cached) && now - cached.At <= CacheGrace)
                {
                    servedKeys.Add(key);
                    results.Add(cached.Device with { IsConnected = true, LastSeen = now });
                    break;
                }
            }
        }

        return results;
    }

    public void Reset()
    {
        lock (_cache) _cache.Clear();
    }

    private static string? ExtractToken(string interfacePath, string prefix)
    {
        var idx = interfacePath.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return null;
        var start = idx + prefix.Length;
        var end = start;
        while (end < interfacePath.Length && char.IsAsciiHexDigit(interfacePath[end])) end++;
        return end == start + 4 ? interfacePath[start..end].ToLowerInvariant() : null;
    }

    private Device? ProbeCollection(string interfacePath, IVendorBatteryProtocol protocol)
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
            if (!protocol.MatchesCollection(caps.UsagePage, caps.InputReportByteLength, caps.OutputReportByteLength))
                return null; // not this protocol's battery collection (mouse/keyboard/etc.)

            var queries = protocol.BuildQueries(caps.UsagePage, caps.InputReportByteLength, caps.OutputReportByteLength);
            for (var i = 0; i < queries.Count; i++)
            {
                var response = Transact(handle, queries[i], Math.Max((int)caps.InputReportByteLength, 64));
                if (response is null) continue;
                var reading = protocol.Parse(i, caps.UsagePage, response);
                if (reading is not { } vr || !vr.IsSane) continue;

                var pid = ExtractToken(interfacePath, "pid_") ?? "0000";
                var name = ReadProductString(handle) ?? protocol.FallbackName(pid);
                var charging = vr.Charging && vr.Percent < 100
                    ? ChargingState.Charging
                    : vr.Charging
                        ? ChargingState.Full
                        : ChargingState.Discharging;
                return new Device
                {
                    Id = DeviceFingerprint.Compute(DeviceFingerprint.GuessCategory(name), protocol.VidToken, pid, name),
                    Name = name,
                    Category = DeviceFingerprint.GuessCategory(name),
                    BatteryPct = vr.Percent,
                    ChargingState = charging,
                    ConnectionType = vr.Connection,
                    VoltageMv = vr.VoltageMv,
                    Source = protocol.Name
                };
            }

            return null;
        }
        finally
        {
            HidD_FreePreparsedData(preparsed);
        }
    }

    /// <summary>
    /// Overlapped write-then-read transaction with a timeout, so a sleeping device
    /// that never replies cannot hang the poll loop. Returns the input report or null.
    /// </summary>
    private static byte[]? Transact(SafeFileHandle handle, byte[] request, int responseLength)
    {
        // Overlapped write (the handle was opened with FILE_FLAG_OVERLAPPED).
        using var writeEvent = new ManualResetEvent(false);
        var writeOv = default(NativeOverlapped);
        writeOv.EventHandle = writeEvent.SafeWaitHandle.DangerousGetHandle();
        if (!WriteFile(handle, request, request.Length, out _, ref writeOv))
        {
            if (Marshal.GetLastWin32Error() != ErrorIoPending) return null;
            if (!writeEvent.WaitOne(ReadTimeoutMs))
            {
                CancelIoEx(handle, ref writeOv);
                return null;
            }
        }

        // Overlapped read with timeout.
        var buffer = new byte[responseLength];
        using var readEvent = new ManualResetEvent(false);
        var readOv = default(NativeOverlapped);
        readOv.EventHandle = readEvent.SafeWaitHandle.DangerousGetHandle();
        if (!ReadFile(handle, buffer, buffer.Length, out _, ref readOv))
        {
            if (Marshal.GetLastWin32Error() != ErrorIoPending) return null;
            if (!readEvent.WaitOne(ReadTimeoutMs))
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
