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
        new LogitechHidppVendorProtocol(),
        new RazerVendorProtocol(),
        new RaigorVendorProtocol(),
        new PlayStationVendorProtocol(),
        new SwitchProVendorProtocol(),
        new LamzuVendorProtocol(),
        new VgnZhouVendorProtocol(),
        new ZowieEcCwVendorProtocol(),
        new ZowieDwVendorProtocol(),
        new MchoseMouseVendorProtocol(),
        new MchoseKeyboardVendorProtocol(),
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
    private readonly HashSet<string> _seenKeys = new(StringComparer.OrdinalIgnoreCase);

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
                if (!vid.Equals(protocol.VidToken, StringComparison.OrdinalIgnoreCase)
                    && protocol.VidTokens?.Contains(vid, StringComparer.OrdinalIgnoreCase) != true) continue;
                if (protocol.Pids is { } pids && !pids.Contains(pid)) continue;

                var key = $"{vid}:{pid}";
                if (servedKeys.Contains(key)) continue; // one device per receiver/pad

                Device? device = null;
                try
                {
                    device = await Task.Run(() => ProbeCollection(path, protocol, infos), ct).ConfigureAwait(false);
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

        // Fire the hotplug hint only when devices that were not present in a
        // previous poll show up, so DeviceManager refreshes promptly on plug-in
        // without re-firing (and re-polling) on every steady-state cycle.
        var firstSnapshot = _seenKeys.Count == 0;
        var appeared = servedKeys.Any(k => !_seenKeys.Contains(k));
        foreach (var key in servedKeys) _seenKeys.Add(key);
        if (!firstSnapshot && appeared) HotplugHint?.Invoke();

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

    private Device? ProbeCollection(string interfacePath, IVendorBatteryProtocol protocol, IReadOnlyList<DeviceInformation>? allInfos = null)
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

            if (protocol.IsPassive)
                return ProbePassive(handle, interfacePath, protocol, caps);

            if (protocol.UsesSplitChannels)
                return ProbeSplit(handle, interfacePath, protocol, caps, allInfos);

            if (protocol.UsesFeatureReports)
                return ProbeFeature(handle, interfacePath, protocol, caps);

            var pid = ExtractToken(interfacePath, "pid_") ?? "0000";
            var queries = protocol.BuildQueries(caps.UsagePage, caps.InputReportByteLength, caps.OutputReportByteLength);
            var multiDeadline = Environment.TickCount64 + protocol.ReadRetryDeadlineMs;
            for (var i = 0; i < queries.Count; i++)
            {
                var response = Transact(handle, queries[i], Math.Max((int)caps.InputReportByteLength, 64));
                if (response is not null)
                {
                    var reading = protocol.Parse(i, caps.UsagePage, response, pid);
                    if (reading is { } vr && vr.IsSane)
                        return BuildDevice(handle, interfacePath, protocol, vr.Percent, vr.Charging, vr.Connection, vr.VoltageMv, vr.Model);
                }

                // Multi-frame replies (e.g. Raigor streams its status page as 8-byte frames):
                // keep reading until one frame parses or the deadline passes.
                while (protocol.ReadRetryDeadlineMs > 0 && Environment.TickCount64 < multiDeadline)
                {
                    var frame = ReadReport(handle, Math.Max((int)caps.InputReportByteLength, 64));
                    if (frame is null) break;
                    var r = protocol.Parse(i, caps.UsagePage, frame, pid);
                    if (r is { } vr && vr.IsSane)
                        return BuildDevice(handle, interfacePath, protocol, vr.Percent, vr.Charging, vr.Connection, vr.VoltageMv, vr.Model);
                }
            }

            return null;
        }
        finally
        {
            HidD_FreePreparsedData(preparsed);
        }
    }

    /// <summary>
    /// Feature-report probe for protocols like Razer: SendFeature + GetFeature with
    /// per-query retries (busy receivers answer 0x01 until ready). Combines the
    /// battery-level query with the charging-flag query; percent comes from the
    /// first reading that actually carries one.
    /// </summary>
    private static Device? ProbeFeature(SafeFileHandle handle, string interfacePath, IVendorBatteryProtocol protocol, in HidCaps caps)
    {
        var featLen = (int)caps.FeatureReportByteLength > 0 ? (int)caps.FeatureReportByteLength : 91;
        var pid = ExtractToken(interfacePath, "pid_") ?? "0000";
        var queries = protocol.BuildFeatureQueries((ushort)featLen, pid);

        int? percent = null;
        var charging = false;
        var sawReading = false;
        for (var qi = 0; qi < queries.Count; qi++)
        {
            for (var attempt = 0; attempt < protocol.MaxAttempts; attempt++)
            {
                var reply = TransactFeature(handle, queries[qi], featLen, protocol.FeatureReadDelayMs);
                if (reply is not null)
                {
                    var reading = protocol.Parse(qi, caps.UsagePage, reply, pid);
                    if (reading is { } vr && vr.IsSane)
                    {
                        sawReading = true;
                        if (vr.PercentKnown && percent is null) percent = vr.Percent;
                        charging |= vr.Charging;
                        break;
                    }
                }

                System.Threading.Thread.Sleep(15); // give a busy receiver time before retrying
            }
        }

        // A sane reply with PercentKnown=false (e.g. Lamzu's "not linked" 0) still identifies the device.
        return sawReading
            ? BuildDevice(handle, interfacePath, protocol, percent ?? 0, charging, protocol.ConnectionFor(pid), null, null)
            : null;
    }

    private static Device BuildDevice(SafeFileHandle handle, string interfacePath, IVendorBatteryProtocol protocol, int percent, bool charging, ConnectionType connection, int? voltageMv, string? model)
    {
        var pid = ExtractToken(interfacePath, "pid_") ?? "0000";
        var vid = ExtractToken(interfacePath, "vid_") ?? protocol.VidToken;
        var product = ReadProductString(handle);
        var name = protocol.NameFor(product, vid, pid) ?? product ?? model ?? protocol.FallbackName(vid, pid);
        var state = charging && percent < 100
            ? ChargingState.Charging
            : charging
                ? ChargingState.Full
                : ChargingState.Discharging;
        return new Device
        {
            Id = DeviceFingerprint.Compute(DeviceFingerprint.GuessCategory(name), protocol.VidToken, pid, name),
            Name = name,
            Category = DeviceFingerprint.GuessCategory(name),
            BatteryPct = percent,
            ChargingState = state,
            ConnectionType = connection,
            VoltageMv = voltageMv,
            Source = protocol.Name
        };
    }

    private static byte[]? TransactFeature(SafeFileHandle handle, byte[] request, int length, int delayMs = 0)
    {
        if (!HidD_SetFeature(handle, request)) return null;
        if (delayMs > 0) System.Threading.Thread.Sleep(delayMs); // some dongles need time to prepare the reply
        var buffer = new byte[length];
        return HidD_GetFeature(handle, buffer, (uint)length) ? buffer : null;
    }

    /// <summary>
    /// Overlapped write-then-read transaction with a timeout, so a sleeping device
    /// that never replies cannot hang the poll loop. Returns the input report or null.
    /// </summary>
    private static byte[]? Transact(SafeFileHandle handle, byte[] request, int responseLength)
    {
        return WriteReport(handle, request) ? ReadReport(handle, responseLength) : null;
    }

    /// <summary>One overlapped output-report write with timeout; the handle was opened with FILE_FLAG_OVERLAPPED.</summary>
    private static bool WriteReport(SafeFileHandle handle, byte[] request)
    {
        using var writeEvent = new ManualResetEvent(false);
        var writeOv = default(NativeOverlapped);
        writeOv.EventHandle = writeEvent.SafeWaitHandle.DangerousGetHandle();
        if (!WriteFile(handle, request, request.Length, out _, ref writeOv))
        {
            if (Marshal.GetLastWin32Error() != ErrorIoPending) return false;
            if (!writeEvent.WaitOne(ReadTimeoutMs))
            {
                CancelIoEx(handle, ref writeOv);
                return false;
            }
        }
        return true;
    }

    private static byte[]? ReadReport(SafeFileHandle handle, int responseLength) => ReadReport(handle, responseLength, ReadTimeoutMs);

    /// <summary>One overlapped input-report read with timeout; shared by Transact, passive probes, multi-frame replies and split-channel probes.</summary>
    private static byte[]? ReadReport(SafeFileHandle handle, int responseLength, int timeoutMs)
    {
        var buffer = new byte[responseLength];
        using var readEvent = new ManualResetEvent(false);
        var readOv = default(NativeOverlapped);
        readOv.EventHandle = readEvent.SafeWaitHandle.DangerousGetHandle();
        if (!ReadFile(handle, buffer, buffer.Length, out _, ref readOv))
        {
            if (Marshal.GetLastWin32Error() != ErrorIoPending) return null;
            if (!readEvent.WaitOne(timeoutMs))
            {
                CancelIoEx(handle, ref readOv);
                return null;
            }
        }

        if (!GetOverlappedResult(handle, ref readOv, out var read, false)) return null;
        return read > 0 ? buffer.AsSpan(0, read).ToArray() : null;
    }

    /// <summary>
    /// Split-channel probe (ZOWIE DW/U2): the battery query is written to the command collection
    /// (usage page FF03), but the reply arrives as an input report on a sibling collection
    /// (usage page FF04) of the same device. Find that sibling, flush stale frames, write the
    /// query, then listen on the reply channel until a frame parses or the deadline passes.
    /// </summary>
    private static Device? ProbeSplit(SafeFileHandle cmdHandle, string cmdPath, IVendorBatteryProtocol protocol, in HidCaps caps, IReadOnlyList<DeviceInformation>? allInfos)
    {
        if (allInfos is null) return null;
        var vid = ExtractToken(cmdPath, "vid_");
        var pid = ExtractToken(cmdPath, "pid_");
        if (vid is null || pid is null) return null;

        foreach (var info in allInfos)
        {
            if (string.Equals(info.Id, cmdPath, StringComparison.OrdinalIgnoreCase)) continue;
            if (!vid.Equals(ExtractToken(info.Id, "vid_"), StringComparison.OrdinalIgnoreCase)) continue;
            if (!pid.Equals(ExtractToken(info.Id, "pid_"), StringComparison.OrdinalIgnoreCase)) continue;

            using var replyHandle = CreateFile(
                info.Id,
                GenericRead | GenericWrite,
                FileShareRead | FileShareWrite,
                IntPtr.Zero,
                OpenExisting,
                FileAttributeNormal | FileFlagOverlapped,
                IntPtr.Zero);
            if (replyHandle.IsInvalid) continue;

            if (!HidD_GetPreparsedData(replyHandle, out var preparsed) || preparsed == IntPtr.Zero) continue;
            try
            {
                if (HidP_GetCaps(preparsed, out var rcaps) != 0) continue;
                if (!protocol.MatchesReplyCollection(rcaps.UsagePage, rcaps.InputReportByteLength, rcaps.OutputReportByteLength)) continue;

                var replyLen = Math.Max((int)rcaps.InputReportByteLength, 64);
                ReadReport(replyHandle, replyLen, 50); // flush stale frames (the reference driver's Flush())

                var queries = protocol.BuildQueries(caps.UsagePage, caps.InputReportByteLength, caps.OutputReportByteLength);
                foreach (var query in queries)
                {
                    if (!WriteReport(cmdHandle, query)) break;
                    var deadline = Environment.TickCount64 + protocol.SplitReadDeadlineMs;
                    while (Environment.TickCount64 < deadline)
                    {
                        var left = (int)(deadline - Environment.TickCount64);
                        var frame = ReadReport(replyHandle, replyLen, Math.Max(left, 1));
                        if (frame is null || frame.Length < 5) break; // deadline passed or a short frame
                        var reading = protocol.Parse(0, caps.UsagePage, frame, pid);
                        if (reading is { } vr && vr.IsSane)
                            return BuildDevice(cmdHandle, cmdPath, protocol, vr.Percent, vr.Charging, vr.Connection, vr.VoltageMv, vr.Model);
                    }
                }
                return null; // matching reply channel found but no plausible battery frame arrived
            }
            finally
            {
                HidD_FreePreparsedData(preparsed);
            }
        }
        return null;
    }

    /// <summary>
    /// Passive probe for protocols that broadcast battery inside regular input reports
    /// (DualShock 4 / DualSense, Switch Pro controllers, listen-only receivers): nothing is
    /// written, we just listen for a few hundred ms and parse the first report that carries
    /// a reading.
    /// </summary>
    private static Device? ProbePassive(SafeFileHandle handle, string interfacePath, IVendorBatteryProtocol protocol, in HidCaps caps)
    {
        var pid = ExtractToken(interfacePath, "pid_") ?? "0000";
        var bufferLen = Math.Max((int)caps.InputReportByteLength, 64);
        var deadline = Environment.TickCount64 + 700;
        while (Environment.TickCount64 < deadline)
        {
            var report = ReadReport(handle, bufferLen);
            if (report is null) continue;
            var reading = protocol.ParsePassive(report, caps.InputReportByteLength, pid);
            if (reading is { } vr && vr.IsSane)
                return BuildDevice(handle, interfacePath, protocol, vr.Percent, vr.Charging, vr.Connection, vr.VoltageMv, vr.Model);
        }
        return null;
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

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_SetFeature(SafeFileHandle hidDeviceObject, byte[] reportBuffer);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_GetFeature(SafeFileHandle hidDeviceObject, byte[] reportBuffer, uint reportBufferLength);

    [DllImport("hid.dll")]
    private static extern uint HidP_GetCaps(IntPtr preparsedData, out HidCaps capabilities);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_GetProductString(SafeFileHandle hidDeviceObject, IntPtr productBuffer, uint bufferLength);
}
