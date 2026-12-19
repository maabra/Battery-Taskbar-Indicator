using System.Runtime.InteropServices;
using System.Text;

namespace TrayCharge.Core.Devices;

/// <summary>
/// Pure, platform-independent parsing helpers for the native macOS providers
/// (GameController + CoreBluetooth). Everything here is unit-testable on any OS;
/// the native interop in this file is defensive and returns empty results when
/// anything is unavailable, so the IORegistry/pmset provider keeps working.
/// </summary>
public static class MacNativeParsing
{
    /// <summary>
    /// Parses a GATT "Battery Level" characteristic value (Bluetooth SIG: a single
    /// unsigned byte, 0-100). Returns null for malformed/empty payloads; values
    /// above 100 are clamped (some vendors misreport 101/255 for "full").
    /// </summary>
    public static int? BatteryLevelFromGattBytes(ReadOnlySpan<byte> data)
    {
        if (data.Length != 1) return null;
        var raw = data[0];
        if (raw > 100) return 100;
        return raw;
    }

    /// <summary>
    /// Converts a GameController <c>GCDeviceBattery.batteryLevel</c> (normalized
    /// 0..1, negative/NaN when unknown) to a 0-100 percentage.
    /// </summary>
    public static int? LevelFromNormalized(float level)
    {
        if (float.IsNaN(level) || level < 0f) return null;
        if (level > 1f) level = 1f;
        return (int)Math.Round(level * 100f, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Maps <c>GCDeviceBatteryState</c> raw values (0 = discharging, 1 = charging,
    /// 2 = fully charged) onto the app's <see cref="ChargingState"/>. Unknown
    /// values map to <see cref="ChargingState.Unknown"/>.
    /// </summary>
    public static ChargingState MapDeviceBatteryState(int rawState) => rawState switch
    {
        0 => ChargingState.Discharging,
        1 => ChargingState.Charging,
        2 => ChargingState.Full,
        _ => ChargingState.Unknown
    };

    /// <summary>Trims/normalizes a vendor-reported device name; null when unusable.</summary>
    public static string? SanitizeDeviceName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var trimmed = raw.Trim();
        // Strip control characters some firmware embeds in USB/BT strings.
        var cleaned = new string(trimmed.Where(c => !char.IsControl(c)).ToArray());
        cleaned = cleaned.Trim();
        if (cleaned.Length == 0) return null;
        return cleaned.Length > 64 ? cleaned[..64] : cleaned;
    }
}

/// <summary>
/// Minimal Objective-C runtime interop for the macOS providers. All calls go
/// through libobjc (always present in a macOS process) via "__Internal"; every
/// consumer guards on <see cref="OperatingSystem.IsMacOS"/> so this never runs
/// elsewhere. Failures surface as exceptions to the providers, which swallow
/// them and degrade to "no data" (the IORegistry provider remains the baseline).
/// Implemented and compile-verified; native behavior awaits macOS hardware.
/// </summary>
internal static partial class MacObjC
{
    // objc_msgSend overloads: only the arities used by these providers.
    [LibraryImport("__Internal", EntryPoint = "objc_msgSend")]
    internal static partial IntPtr Send(IntPtr rcv, IntPtr sel);

    [LibraryImport("__Internal", EntryPoint = "objc_msgSend")]
    internal static partial IntPtr Send1(IntPtr rcv, IntPtr sel, IntPtr arg);

    [LibraryImport("__Internal", EntryPoint = "objc_msgSend")]
    internal static partial IntPtr Send2(IntPtr rcv, IntPtr sel, IntPtr arg1, IntPtr arg2);

    [LibraryImport("__Internal", EntryPoint = "objc_msgSend")]
    internal static partial IntPtr SendInt(IntPtr rcv, IntPtr sel);

    [LibraryImport("__Internal", EntryPoint = "objc_msgSend")]
    internal static partial float SendFloat(IntPtr rcv, IntPtr sel);

    [LibraryImport("__Internal", EntryPoint = "objc_msgSend")]
    internal static partial double SendDouble(IntPtr rcv, IntPtr sel);

    [LibraryImport("__Internal", EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static partial bool SendBool(IntPtr rcv, IntPtr sel);

    [LibraryImport("__Internal", EntryPoint = "sel_registerName")]
    private static partial IntPtr SelRegister([MarshalAs(UnmanagedType.LPStr)] string name);

    [LibraryImport("__Internal", EntryPoint = "objc_getClass")]
    private static partial IntPtr GetClassPtr([MarshalAs(UnmanagedType.LPStr)] string name);

    [LibraryImport("__Internal", EntryPoint = "objc_getProtocol")]
    private static partial IntPtr GetProtocolPtr([MarshalAs(UnmanagedType.LPStr)] string name);

    [LibraryImport("__Internal", EntryPoint = "objc_allocateClassPair")]
    private static partial IntPtr AllocateClassPair(IntPtr baseClass, [MarshalAs(UnmanagedType.LPStr)] string name, UIntPtr extraBytes);

    [LibraryImport("__Internal", EntryPoint = "class_addProtocol")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static partial bool AddProtocol(IntPtr cls, IntPtr protocol);

    [LibraryImport("__Internal", EntryPoint = "class_addMethod")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static partial bool AddMethod(IntPtr cls, IntPtr sel, IntPtr imp, [MarshalAs(UnmanagedType.LPStr)] string types);

    [LibraryImport("__Internal", EntryPoint = "dispatch_get_main_queue")]
    internal static partial IntPtr MainQueue();

    [LibraryImport("__Internal", EntryPoint = "CFRetain")]
    private static partial IntPtr Retain(IntPtr obj);

    private static readonly Dictionary<string, IntPtr> _selectors = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, IntPtr> _classes = new(StringComparer.Ordinal);
    private static readonly object _cacheGate = new();

    internal static IntPtr Sel(string name)
    {
        lock (_cacheGate)
        {
            if (!_selectors.TryGetValue(name, out var sel))
            {
                sel = SelRegister(name);
                if (sel == IntPtr.Zero) throw new InvalidOperationException($"sel_registerName failed for '{name}'");
                _selectors[name] = sel;
            }
            return sel;
        }
    }

    internal static IntPtr Class(string name)
    {
        lock (_cacheGate)
        {
            if (!_classes.TryGetValue(name, out var cls))
            {
                cls = GetClassPtr(name);
                if (cls == IntPtr.Zero) throw new InvalidOperationException($"objc_getClass failed for '{name}'");
                _classes[name] = cls;
            }
            return cls;
        }
    }

    internal static IntPtr Protocol(string name)
    {
        var proto = GetProtocolPtr(name);
        if (proto == IntPtr.Zero) throw new InvalidOperationException($"objc_getProtocol failed for '{name}'");
        return proto;
    }

    internal static IntPtr AllocateClass(IntPtr baseClass, string name, UIntPtr extraBytes)
    {
        var cls = AllocateClassPair(baseClass, name, extraBytes);
        if (cls == IntPtr.Zero) throw new InvalidOperationException($"objc_allocateClassPair failed for '{name}'");
        return cls;
    }

    internal static void AddMethod(IntPtr cls, string selector, IntPtr imp, string types)
    {
        if (!AddMethod(cls, Sel(selector), imp, types))
            throw new InvalidOperationException($"class_addMethod failed for '{selector}'");
    }

    internal static void AddProtocol(IntPtr cls, string protocolName)
    {
        if (!AddProtocol(cls, Protocol(protocolName)))
            throw new InvalidOperationException($"class_addProtocol failed for '{protocolName}'");
    }

    /// <summary>NSString -> managed string; null for NULL pointers.</summary>
    internal static string? NSStringToUtf8(IntPtr nsstr)
    {
        if (nsstr == IntPtr.Zero) return null;
        var utf8 = Send(nsstr, Sel("UTF8String"));
        return utf8 == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(utf8);
    }

    /// <summary>Managed string -> autoreleased-free NSString (caller does not own).</summary>
    internal static IntPtr Utf8ToNSString(string value)
    {
        var buffer = Marshal.StringToCoTaskMemUTF8(value);
        try
        {
            var nsstr = Send1(Class("NSString"), Sel("stringWithUTF8String:"), buffer);
            if (nsstr == IntPtr.Zero) throw new InvalidOperationException("NSString stringWithUTF8String: failed");
            return nsstr;
        }
        finally
        {
            Marshal.FreeCoTaskMem(buffer);
        }
    }

    /// <summary>NSArray -> element at index (not retained).</summary>
    internal static IntPtr ArrayObject(IntPtr array, int index) =>
        Send1(array, Sel("objectAtIndex:"), (IntPtr)index);

    internal static int ArrayCount(IntPtr array)
    {
        if (array == IntPtr.Zero) return 0;
        var count = SendInt(array, Sel("count"));
        return count is < 0 or > 4096 ? 0 : (int)count;
    }

    /// <summary>NSArray of one element: @[obj].</summary>
    internal static IntPtr OneElementArray(IntPtr obj)
    {
        var span = GC.AllocateUninitializedArray<IntPtr>(1);
        span[0] = obj;
        return NewArray(span);
    }

    internal static IntPtr NewArray(ReadOnlySpan<IntPtr> objects)
    {
        if (objects.Length == 0) return Send(Class("NSArray"), Sel("array"));
        var buffer = GCHandle.Alloc(objects.ToArray(), GCHandleType.Pinned);
        try
        {
            var arr = Send2(Class("NSArray"), Sel("arrayWithObjects:count:"),
                buffer.AddrOfPinnedObject(), (IntPtr)objects.Length);
            if (arr == IntPtr.Zero) throw new InvalidOperationException("NSArray arrayWithObjects:count: failed");
            return arr;
        }
        finally
        {
            buffer.Free();
        }
    }

    /// <summary>NSData -> byte[]; null for empty/oversized payloads.</summary>
    internal static byte[]? NSDataToBytes(IntPtr data, int maxBytes = 64)
    {
        if (data == IntPtr.Zero) return null;
        var len = SendInt(data, Sel("length"));
        if (len <= 0 || len > maxBytes) return null;
        var ptr = Send(data, Sel("bytes"));
        if (ptr == IntPtr.Zero) return null;
        var buffer = new byte[(int)len];
        Marshal.Copy(ptr, buffer, 0, (int)len);
        return buffer;
    }

    /// <summary>Retains an ObjC object so raw pointers stay valid while cached.</summary>
    internal static IntPtr RetainObject(IntPtr obj) => obj == IntPtr.Zero ? obj : Retain(obj);
}

/// <summary>
/// GameController framework provider: reports connected game controllers
/// (DualSense, DualShock, Xbox, Switch Pro, MFi pads, ...) with battery level
/// and charge state via GCController/GCDeviceBattery. Synchronous, stateless
/// queries - no delegates required. Implemented and compile-verified on the
/// build host; native behavior awaits macOS hardware.
/// </summary>
public sealed class MacGameControllerProvider : IDeviceProvider
{
    public string Name => "GameController";
    public bool IsSupported => OperatingSystem.IsMacOS();

#pragma warning disable CS0067
    public event Action? HotplugHint;
#pragma warning restore CS0067

    private readonly DiagnosticsLog? _log;
    private long _failureLogged;

    public MacGameControllerProvider(DiagnosticsLog? log = null) => _log = log;

    public Task<IReadOnlyList<Device>> PollAsync(CancellationToken ct) =>
        Task.Run(() => PollCore(ct), ct);

    private IReadOnlyList<Device> PollCore(CancellationToken ct)
    {
        var results = new List<Device>();
        if (!IsSupported) return results;
        ct.ThrowIfCancellationRequested();

        try
        {
            // +[GCController controllersWithOptions:] with options 0 = all controllers.
            var gcClass = MacObjC.Class("GCController");
            var controllers = MacObjC.Send1(gcClass, MacObjC.Sel("controllersWithOptions:"), IntPtr.Zero);
            var count = MacObjC.ArrayCount(controllers);

            for (var i = 0; i < count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var controller = MacObjC.ArrayObject(controllers, i);
                if (controller == IntPtr.Zero) continue;

                var vendor = MacNativeParsing.SanitizeDeviceName(MacObjC.NSStringToUtf8(MacObjC.Send(controller, MacObjC.Sel("vendorName"))));
                var name = vendor ?? "Controller";
                var category = DeviceFingerprint.GuessCategory(name);
                if (category == DeviceCategory.Other) category = DeviceCategory.Gamepad;

                int? pct = null;
                var state = ChargingState.Unknown;
                var battery = MacObjC.Send(controller, MacObjC.Sel("battery"));
                if (battery != IntPtr.Zero)
                {
                    pct = MacNativeParsing.LevelFromNormalized(MacObjC.SendFloat(battery, MacObjC.Sel("batteryLevel")));
                    state = MacNativeParsing.MapDeviceBatteryState((int)MacObjC.SendInt(battery, MacObjC.Sel("state")));
                }

                var id = DeviceFingerprint.Compute(category, "apple", null, name);
                results.Add(new Device
                {
                    Id = id,
                    Name = name,
                    Category = category,
                    BatteryPct = pct,
                    ChargingState = state,
                    ConnectionType = ConnectionType.Bluetooth,
                    LastSeen = DateTimeOffset.UtcNow,
                    PollIntervalMs = 15_000,
                    IsConnected = true,
                    Source = Name
                });
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // One log line, then stay quiet: frameworks missing or BT off is normal.
            if (Interlocked.Increment(ref _failureLogged) == 1)
                _log?.Info(Name, $"GameController query failed ({ex.GetType().Name}: {ex.Message}); falling back to IORegistry.");
        }

        return results;
    }

    public void Reset() { }
}

/// <summary>
/// CoreBluetooth provider: scans for peripherals advertising the Bluetooth SIG
/// Battery Service (0x180F / 0x2A19), connects, reads the level characteristic,
/// and refreshes cached peripherals periodically. Covers third-party BT devices
/// (headsets, earbuds, mice) that the IORegistry provider cannot see.
///
/// The CBCentralManager delegate is a dynamically allocated ObjC class whose
/// IMPs point at managed delegates marshalled via Marshal.GetFunctionPointerForDelegate.
/// Callbacks run on the main queue (the Avalonia/AppKit run loop), so all state
/// is guarded by a lock. Implemented and compile-verified; native behavior
/// awaits macOS hardware. Any failure degrades to "no data" - the IORegistry
/// provider (added alongside this one) remains the baseline.
/// </summary>
public sealed class MacCoreBluetoothProvider : IDeviceProvider
{
    private const string BatteryServiceUuid = "180F";
    private const string BatteryLevelCharUuid = "2A19";
    private const int RefreshAfterMs = 60_000;
    private const int MaxKnownPeripherals = 32;

    // CBCentralManagerState: 0 reset... 5 poweredOn.
    private const int StatePoweredOn = 5;

    private readonly DiagnosticsLog? _log;
    private readonly object _gate = new();
    private readonly Dictionary<string, CachedPeripheral> _known = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _rssiByUuid = new(StringComparer.Ordinal);

    // Keep delegate instances alive for the app lifetime (IMPs point at them).
    private readonly DidUpdateStateFn _didUpdateState;
    private readonly DidDiscoverFn _didDiscover;
    private readonly DidDiscoverServicesFn _didDiscoverServices;
    private readonly DidDiscoverCharsFn _didDiscoverChars;
    private readonly DidUpdateValueFn _didUpdateValue;
    private readonly DidDisconnectFn _didDisconnect;

    private IntPtr _central;
    private bool _initialized;
    private bool _fatal;
    private long _lastRefreshUtcMs;

    public string Name => "CoreBluetooth";
    public bool IsSupported => OperatingSystem.IsMacOS();

    public event Action? HotplugHint;

    public MacCoreBluetoothProvider(DiagnosticsLog? log = null)
    {
        _log = log;
        _didUpdateState = OnDidUpdateState;
        _didDiscover = OnDidDiscover;
        _didDiscoverServices = OnDidDiscoverServices;
        _didDiscoverChars = OnDidDiscoverChars;
        _didUpdateValue = OnDidUpdateValue;
        _didDisconnect = OnDidDisconnect;
    }

    private sealed class CachedPeripheral
    {
        public required IntPtr Peripheral;   // retained
        public IntPtr BatteryCharacteristic; // retained
        public required string Uuid;
        public long LastReadUtcMs;
        public int? LastLevelPct;
        public ChargingState LastState = ChargingState.Unknown;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void DidUpdateStateFn(IntPtr self, IntPtr sel, IntPtr central);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void DidDiscoverFn(IntPtr self, IntPtr sel, IntPtr central, IntPtr peripheral, IntPtr advData, IntPtr rssi);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void DidDiscoverServicesFn(IntPtr self, IntPtr sel, IntPtr central, IntPtr services, IntPtr error);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void DidDiscoverCharsFn(IntPtr self, IntPtr sel, IntPtr central, IntPtr service, IntPtr error);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void DidUpdateValueFn(IntPtr self, IntPtr sel, IntPtr central, IntPtr characteristic, IntPtr error);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void DidDisconnectFn(IntPtr self, IntPtr sel, IntPtr central, IntPtr peripheral, IntPtr error);

    /// <summary>
    /// Type encodings follow the ObjC runtime convention: self at offset 0,
    /// _cmd occupies offset 8 (counted in the total size but not listed),
    /// arguments from offset 16 in 8-byte steps.
    /// </summary>
    public Task<IReadOnlyList<Device>> PollAsync(CancellationToken ct)
    {
        if (!IsSupported || _fatal) return Task.FromResult<IReadOnlyList<Device>>(Array.Empty<Device>());

        try
        {
            EnsureStarted();
            MaybeRefresh();
        }
        catch (Exception ex)
        {
            if (Interlocked.Increment(ref _failureLogged) == 1)
                _log?.Info(Name, $"CoreBluetooth init/refresh failed ({ex.GetType().Name}: {ex.Message}); IORegistry fallback stays active.");
            if (ex is not InvalidOperationException) _fatal = true;
        }

        lock (_gate)
        {
            var now = DateTimeOffset.UtcNow;
            var list = new List<Device>(_known.Count);
            foreach (var cached in _known.Values)
            {
                if (cached.LastReadUtcMs == 0 || cached.LastLevelPct is not int pct) continue; // discovered but not read yet
                var name = MacObjC.NSStringToUtf8(MacObjC.Send(cached.Peripheral, MacObjC.Sel("name"))) ?? "Bluetooth Device";
                name = MacNativeParsing.SanitizeDeviceName(name) ?? "Bluetooth Device";
                var category = DeviceFingerprint.GuessCategory(name);
                var id = DeviceFingerprint.Compute(category, "apple", null, name);
                _rssiByUuid.TryGetValue(cached.Uuid, out var rssi);
                list.Add(new Device
                {
                    Id = id,
                    Name = name,
                    Category = category,
                    BatteryPct = pct,
                    ChargingState = cached.LastState,
                    ConnectionType = ConnectionType.Bluetooth,
                    LastSeen = DateTimeOffset.FromUnixTimeMilliseconds(cached.LastReadUtcMs > 0 ? cached.LastReadUtcMs : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()),
                    Rssi = rssi == 0 ? null : rssi,
                    PollIntervalMs = 30_000,
                    IsConnected = true,
                    Source = Name
                });
            }
            return Task.FromResult<IReadOnlyList<Device>>(list);
        }
    }

    private long _failureLogged;

    private void EnsureStarted()
    {
        lock (_gate)
        {
            if (_initialized || _fatal) return;
            _initialized = true;

            var cls = MacObjC.AllocateClass(MacObjC.Class("NSObject"), "TrayChargeBTDelegate", UIntPtr.Zero);
            MacObjC.AddProtocol(cls, "CBCentralManagerDelegate");
            MacObjC.AddMethod(cls, "centralManagerDidUpdateState:",
                Marshal.GetFunctionPointerForDelegate(_didUpdateState), "v24@0:8@16");
            MacObjC.AddMethod(cls, "centralManager:didDiscoverPeripheral:advertisementData:RSSI:",
                Marshal.GetFunctionPointerForDelegate(_didDiscover), "v48@0:8@16@24@32@40");
            MacObjC.AddMethod(cls, "centralManager:didDiscoverServices:error:",
                Marshal.GetFunctionPointerForDelegate(_didDiscoverServices), "v40@0:8@16@24@32");
            MacObjC.AddMethod(cls, "centralManager:didDiscoverCharacteristicsForService:error:",
                Marshal.GetFunctionPointerForDelegate(_didDiscoverChars), "v40@0:8@16@24@32");
            MacObjC.AddMethod(cls, "centralManager:didUpdateValueForCharacteristic:error:",
                Marshal.GetFunctionPointerForDelegate(_didUpdateValue), "v40@0:8@16@24@32");
            MacObjC.AddMethod(cls, "centralManager:didDisconnectPeripheral:error:",
                Marshal.GetFunctionPointerForDelegate(_didDisconnect), "v40@0:8@16@24@32");

            var instance = MacObjC.Send(MacObjC.Send(cls, MacObjC.Sel("alloc")), MacObjC.Sel("init"));
            if (instance == IntPtr.Zero) throw new InvalidOperationException("Could not instantiate BT delegate");

            var managerClass = MacObjC.Class("CBCentralManager");
            _central = MacObjC.Send2(
                MacObjC.Send(managerClass, MacObjC.Sel("alloc")),
                MacObjC.Sel("initWithDelegate:queue:"),
                instance,
                MacObjC.MainQueue());
            if (_central == IntPtr.Zero) throw new InvalidOperationException("Could not create CBCentralManager");
            // Scan begins in centralManagerDidUpdateState: once Bluetooth powers on.
        }
    }

    private void StartScan()
    {
        var uuid = MacObjC.Send1(MacObjC.Class("CBUUID"), MacObjC.Sel("UUIDWithString:"),
            MacObjC.Utf8ToNSString(BatteryServiceUuid));
        var services = MacObjC.OneElementArray(uuid);
        MacObjC.Send2(_central, MacObjC.Sel("scanForPeripheralsWithServices:options:"), services, IntPtr.Zero);
    }

    private void MaybeRefresh()
    {
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        long last;
        lock (_gate) last = _lastRefreshUtcMs;
        if (nowMs - last < RefreshAfterMs) return;

        List<CachedPeripheral> snapshot;
        lock (_gate)
        {
            _lastRefreshUtcMs = nowMs;
            snapshot = _known.Values.Where(c => c.BatteryCharacteristic != IntPtr.Zero).ToList();
        }

        foreach (var cached in snapshot)
            MacObjC.Send1(_central, MacObjC.Sel("readValueForCharacteristic:"), cached.BatteryCharacteristic);
    }

    // ---- Delegate callbacks (run on the main queue) ----

    private void OnDidUpdateState(IntPtr self, IntPtr sel, IntPtr central)
    {
        try
        {
            var state = (int)MacObjC.SendInt(central, MacObjC.Sel("state"));
            if (state == StatePoweredOn) StartScan();
        }
        catch (Exception ex)
        {
            _log?.Info(Name, $"state callback failed ({ex.Message}).");
        }
    }

    private void OnDidDiscover(IntPtr self, IntPtr sel, IntPtr central, IntPtr peripheral, IntPtr advData, IntPtr rssi)
    {
        try
        {
            if (peripheral == IntPtr.Zero) return;
            var uuid = UuidStringOf(peripheral);
            if (uuid is null) return;

            lock (_gate)
            {
                if (_rssiByUuid.Count > MaxKnownPeripherals * 4) _rssiByUuid.Clear();
                var rssiVal = MacObjC.SendDouble(rssi, MacObjC.Sel("doubleValue"));
                if (!double.IsNaN(rssiVal)) _rssiByUuid[uuid] = (int)Math.Round(rssiVal);

                if (!_known.ContainsKey(uuid))
                {
                    if (_known.Count >= MaxKnownPeripherals) return;
                    _known[uuid] = new CachedPeripheral
                    {
                        Peripheral = MacObjC.RetainObject(peripheral),
                        Uuid = uuid
                    };
                }
            }

            // Connecting triggers automatic service discovery.
            MacObjC.Send2(central, MacObjC.Sel("connectPeripheral:options:"), peripheral, IntPtr.Zero);
        }
        catch (Exception ex)
        {
            _log?.Info(Name, $"discover callback failed ({ex.Message}).");
        }
    }

    private void OnDidDiscoverServices(IntPtr self, IntPtr sel, IntPtr central, IntPtr services, IntPtr error)
    {
        try
        {
            if (error != IntPtr.Zero) return;
            var count = MacObjC.ArrayCount(services);
            var charUuid = MacObjC.Send1(MacObjC.Class("CBUUID"), MacObjC.Sel("UUIDWithString:"),
                MacObjC.Utf8ToNSString(BatteryLevelCharUuid));
            var charArray = MacObjC.OneElementArray(charUuid);

            for (var i = 0; i < count; i++)
            {
                var service = MacObjC.ArrayObject(services, i);
                if (service == IntPtr.Zero) continue;
                var peripheral = MacObjC.Send(service, MacObjC.Sel("service"));
                if (peripheral == IntPtr.Zero) continue;
                MacObjC.Send2(peripheral, MacObjC.Sel("discoverCharacteristics:forService:"), charArray, service);
            }
        }
        catch (Exception ex)
        {
            _log?.Info(Name, $"services callback failed ({ex.Message}).");
        }
    }

    private void OnDidDiscoverChars(IntPtr self, IntPtr sel, IntPtr central, IntPtr service, IntPtr error)
    {
        try
        {
            if (error != IntPtr.Zero) return;
            var chars = MacObjC.Send(service, MacObjC.Sel("characteristics"));
            var count = MacObjC.ArrayCount(chars);
            for (var i = 0; i < count; i++)
            {
                var ch = MacObjC.ArrayObject(chars, i);
                if (ch == IntPtr.Zero) continue;
                var uuid = MacObjC.NSStringToUtf8(MacObjC.Send(MacObjC.Send(ch, MacObjC.Sel("UUID")), MacObjC.Sel("UUIDString")));
                if (uuid is null || !uuid.EndsWith(BatteryLevelCharUuid, StringComparison.OrdinalIgnoreCase)) continue;

                // Remember it for periodic refreshes (retain so the pointer stays valid).
                var peripheral = MacObjC.Send(service, MacObjC.Sel("service"));
                var puuid = UuidStringOf(peripheral);
                if (puuid is not null)
                {
                    lock (_gate)
                    {
                        if (_known.TryGetValue(puuid, out var cached))
                        {
                            cached.BatteryCharacteristic = MacObjC.RetainObject(ch);
                        }
                    }
                }

                MacObjC.Send1(central, MacObjC.Sel("readValueForCharacteristic:"), ch);
            }
        }
        catch (Exception ex)
        {
            _log?.Info(Name, $"characteristics callback failed ({ex.Message}).");
        }
    }

    private void OnDidUpdateValue(IntPtr self, IntPtr sel, IntPtr central, IntPtr characteristic, IntPtr error)
    {
        try
        {
            if (error != IntPtr.Zero || characteristic == IntPtr.Zero) return;
            var value = MacObjC.Send(characteristic, MacObjC.Sel("value"));
            var bytes = MacObjC.NSDataToBytes(value);
            if (bytes is null) return;
            var pct = MacNativeParsing.BatteryLevelFromGattBytes(bytes);
            if (pct is null) return;

            var service = MacObjC.Send(characteristic, MacObjC.Sel("service"));
            var peripheral = MacObjC.Send(service, MacObjC.Sel("service"));
            var uuid = UuidStringOf(peripheral);
            if (uuid is null) return;

            lock (_gate)
            {
                if (_known.TryGetValue(uuid, out var cached))
                {
                    cached.LastLevelPct = pct.Value;
                    cached.LastState = ChargingState.Unknown; // GATT battery service has no charge-state channel
                    cached.LastReadUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                }
            }

            HotplugHint?.Invoke();
        }
        catch (Exception ex)
        {
            _log?.Info(Name, $"value callback failed ({ex.Message}).");
        }
    }

    private void OnDidDisconnect(IntPtr self, IntPtr sel, IntPtr central, IntPtr peripheral, IntPtr error)
    {
        try
        {
            var uuid = UuidStringOf(peripheral);
            if (uuid is null) return;
            bool removed;
            lock (_gate) removed = _known.Remove(uuid);
            if (removed) HotplugHint?.Invoke();
        }
        catch (Exception ex)
        {
            _log?.Info(Name, $"disconnect callback failed ({ex.Message}).");
        }
    }

    private static string? UuidStringOf(IntPtr peripheral)
    {
        if (peripheral == IntPtr.Zero) return null;
        var identifier = MacObjC.Send(peripheral, MacObjC.Sel("identifier"));
        return MacObjC.NSStringToUtf8(MacObjC.Send(identifier, MacObjC.Sel("UUIDString")));
    }

    public void Reset()
    {
        lock (_gate)
        {
            _known.Clear();
            _rssiByUuid.Clear();
            _lastRefreshUtcMs = 0;
        }
    }
}
