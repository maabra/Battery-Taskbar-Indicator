using TrayCharge.Core.Devices;
using TrayCharge.Core.Devices.Hid;

namespace TrayCharge.Tests;

/// <summary>Runs the vendor HID engine against scripted devices instead of hardware.</summary>
public sealed class VendorHidScannerTests
{
    private sealed class FakeCollection(string id, string vid, string pid, HidCollectionCaps caps) : IHidCollection, IHidChannel
    {
        public string Id => id;
        public string Vid => vid;
        public string Pid => pid;
        public HidCollectionCaps Caps => caps;
        public string? ProductName { get; init; }

        public bool Denied { get; set; }
        public int Opens { get; private set; }
        public List<byte[]> Written { get; } = [];
        public Queue<byte[]> Input { get; } = new();
        public Action<byte[]>? OnWrite { get; set; }
        public Func<byte[], byte[]?>? OnFeature { get; set; }
        private byte[]? _feature;

        public IHidChannel? Open()
        {
            Opens++;
            return Denied ? null : this;
        }

        public bool Write(byte[] report)
        {
            Written.Add(report);
            OnWrite?.Invoke(report);
            return true;
        }

        public byte[]? Read(int timeoutMs) => Input.TryDequeue(out var report) ? report : null;

        public bool SetFeature(byte[] report)
        {
            Written.Add(report);
            _feature = OnFeature?.Invoke(report);
            return true;
        }

        public byte[]? GetFeature(byte reportId, int length) => _feature;
        public void Dispose() { }
    }

    private DateTimeOffset _now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private VendorHidScanner NewScanner() => new(VendorProtocols.All, clock: () => _now);

    // ---------- shared engine ----------

    private static byte[] VxeReply(byte percent, byte charging = 0)
    {
        var r = new byte[17];
        (r[0], r[1], r[6], r[7]) = (0x08, 0x04, percent, charging);
        return r;
    }

    private static FakeCollection Vxe(Func<byte[]?> reply)
    {
        var c = new FakeCollection("vxe", "373b", "1085", new(0xFF02, 17, 17, 0)) { ProductName = "VXE R1 Mouse" };
        c.OnWrite = _ => { if (reply() is { } r) c.Input.Enqueue(r); };
        return c;
    }

    [Fact]
    public void Query_SkipsForeignCollections_AndUnrelatedFrames()
    {
        var mouse = new FakeCollection("a", "373b", "1085", new(0x0001, 8, 0, 0));
        var vendor = Vxe(() => VxeReply(64));
        vendor.Input.Enqueue([0x03, 1, 2, 3]); // a stray notification arrives first

        var device = Assert.Single(NewScanner().Scan([mouse, vendor]));
        Assert.Equal(64, device.BatteryPct);
        Assert.Equal("VXE R1 Mouse", device.Name);
        Assert.Equal(DeviceCategory.Mouse, device.Category);
        Assert.Empty(mouse.Written);
    }

    [Fact]
    public void LiveReading_WinsOverCache_AndSleepingDeviceIsServedFromCache()
    {
        byte? level = 70;
        var vendor = Vxe(() => level is { } l ? VxeReply(l) : null);
        // The collection that never answers comes first, as it does on real receivers.
        var mouse = new FakeCollection("a", "373b", "1085", new(0x0001, 8, 0, 0));
        var scanner = NewScanner();

        Assert.Equal(70, scanner.Scan([mouse, vendor])[0].BatteryPct);
        level = 69;
        _now += TimeSpan.FromMinutes(1);
        Assert.Equal(69, scanner.Scan([mouse, vendor])[0].BatteryPct);

        level = null;
        _now += TimeSpan.FromMinutes(5);
        Assert.Equal(69, scanner.Scan([mouse, vendor])[0].BatteryPct);
        _now += TimeSpan.FromMinutes(6);
        Assert.Empty(scanner.Scan([mouse, vendor]));
    }

    [Fact]
    public void SilentReceiver_IsAskedLessOften_UntilItIsReplugged()
    {
        var vendor = Vxe(() => null);
        var scanner = NewScanner();
        for (var i = 0; i < 10; i++) scanner.Scan([vendor]);
        Assert.Equal(VendorHidScanner.SilentScansBeforeBackoff, vendor.Opens);

        _now += VendorHidScanner.SilentRetry;
        scanner.Scan([vendor]);
        Assert.Equal(VendorHidScanner.SilentScansBeforeBackoff + 1, vendor.Opens);

        scanner.Scan([]); // unplugged
        scanner.Scan([vendor]);
        Assert.Equal(VendorHidScanner.SilentScansBeforeBackoff + 2, vendor.Opens);
    }

    [Fact]
    public void DeniedCollection_YieldsNothing()
    {
        var vendor = Vxe(() => VxeReply(50));
        vendor.Denied = true;
        Assert.Empty(NewScanner().Scan([vendor]));
    }

    [Fact]
    public void Writes_ArePaddedToTheCollectionsReportLength()
    {
        var zowie = new FakeCollection("z", "04a5", "8006", new(0xFF00, 65, 65, 0));
        zowie.OnWrite = _ => zowie.Input.Enqueue([0xA0, 0x0F, 0]); // 4000 mV
        var device = Assert.Single(NewScanner().Scan([zowie]));
        Assert.Equal(75, device.BatteryPct);
        Assert.Equal(65, zowie.Written[0].Length);
        Assert.Equal([0x00, 0xA5, 0x03], zowie.Written[0][..3]);
    }

    [Fact]
    public void UnlinkedMouse_HasUnknownLevel_NotZero()
    {
        var zowie = new FakeCollection("z", "04a5", "8006", new(0xFF00, 65, 65, 0));
        zowie.OnWrite = _ => zowie.Input.Enqueue([0, 0, 0]);
        Assert.Null(Assert.Single(NewScanner().Scan([zowie])).BatteryPct);
    }

    [Fact]
    public void Razer_MergesLevelAndCharging()
    {
        var razer = new FakeCollection("r", "1532", "00b7", new(0x0001, 8, 0, 91)) { ProductName = "Razer DeathAdder V3 Pro" };
        razer.OnFeature = q =>
        {
            var r = (byte[])q.Clone();
            r[1] = 0x02; // status: successful
            r[1 + 9] = (byte)(q[8] == RazerVendorProtocol.IdBattery ? 128 : 1);
            byte crc = 0;
            for (var i = 2; i < 88; i++) crc ^= r[1 + i];
            r[1 + 88] = crc;
            return r;
        };
        var device = Assert.Single(NewScanner().Scan([razer]));
        Assert.Equal(50, device.BatteryPct);
        Assert.Equal(ChargingState.Charging, device.ChargingState);
    }

    [Fact]
    public void FeatureQueryLongerThanTheCollection_IsNotSent()
    {
        var keyboard = new FakeCollection("r", "1532", "00b7", new(0x0001, 8, 0, 16));
        Assert.Empty(NewScanner().Scan([keyboard]));
        Assert.Empty(keyboard.Written);
    }

    // ---------- Logitech HID++ 2.0 ----------

    private const byte NameIndex = 2, BatteryIndex = 6;

    /// <summary>A Lightspeed or Unifying receiver with scripted devices in its slots.</summary>
    private static FakeCollection Logitech(params (int Slot, string Name, byte Kind, bool Unified, byte[] Battery)[] paired)
    {
        var c = new FakeCollection("logi", "046d", "c547", new(0xFF00, 20, 20, 0)) { ProductName = "USB Receiver" };
        c.OnWrite = q =>
        {
            Assert.Equal(20, q.Length);
            Assert.Equal(0x11, q[0]);
            var device = paired.FirstOrDefault(p => p.Slot == q[1]);
            if (device.Name is null) return; // empty slot
            var function = q[3] >> 4;
            var feature = (ushort)((q[4] << 8) | q[5]);
            byte[] data = (q[2], function) switch
            {
                (0, 0) => feature switch
                {
                    LogitechHidppVendorProtocol.DeviceNameFeature => [NameIndex],
                    LogitechHidppVendorProtocol.UnifiedBatteryFeature => [device.Unified ? BatteryIndex : (byte)0],
                    LogitechHidppVendorProtocol.BatteryStatusFeature => [device.Unified ? (byte)0 : BatteryIndex],
                    _ => [0]
                },
                (NameIndex, 0) => [(byte)device.Name.Length],
                (NameIndex, 1) => System.Text.Encoding.ASCII.GetBytes(device.Name).Skip(q[4]).Take(16).ToArray(),
                (NameIndex, 2) => [device.Kind],
                (BatteryIndex, 1) when device.Unified => device.Battery,
                (BatteryIndex, 0) when !device.Unified => device.Battery,
                _ => throw new InvalidOperationException($"Unexpected request to feature {q[2]} function {function}")
            };
            var reply = new byte[20];
            q.AsSpan(0, 4).CopyTo(reply);
            data.CopyTo(reply, 4);
            c.Input.Enqueue([0x11, q[1], 9, 0x00, .. new byte[16]]); // an unsolicited event in between
            c.Input.Enqueue(reply);
        };
        return c;
    }

    [Fact]
    public void Logitech_ReportsEveryPairedDevice()
    {
        var receiver = Logitech(
            (1, "G502 X LIGHTSPEED", 3, true, [42, 4, 0]),
            (3, "K270", 0, false, [95, 90, 1]));
        var devices = NewScanner().Scan([receiver]);

        Assert.Equal(["Logitech G502 X LIGHTSPEED", "Logitech K270"], devices.Select(d => d.Name));
        Assert.Equal([DeviceCategory.Mouse, DeviceCategory.Keyboard], devices.Select(d => d.Category));
        Assert.Equal([42, 95], devices.Select(d => d.BatteryPct));
        Assert.Equal([ChargingState.Discharging, ChargingState.Charging], devices.Select(d => d.ChargingState));
        Assert.Equal(2, devices.Select(d => d.Id).Distinct().Count());
    }

    [Fact]
    public void Logitech_ErrorReply_EndsTheRequest()
    {
        var c = new FakeCollection("logi", "046d", "c52b", new(0xFF00, 20, 20, 0));
        c.OnWrite = q => c.Input.Enqueue([0x11, q[1], 0xFF, q[2], q[3], 0x05, .. new byte[14]]);
        Assert.Empty(NewScanner().Scan([c]));
        Assert.Equal(LogitechHidppVendorProtocol.SlotCount, c.Written.Count);
    }

    [Theory]
    [InlineData(42, 4, 0, 42, false, true)]
    [InlineData(0, 2, 0, 15, false, true)]  // no fuel gauge: "low" flag only
    [InlineData(88, 8, 1, 88, true, true)]
    [InlineData(0, 0, 3, 100, true, true)]  // charge complete
    [InlineData(0, 0, 1, 0, true, false)]   // charging, level not measurable
    public void Logitech_UnifiedBattery(byte pct, byte flags, byte status, int expected, bool charging, bool known)
    {
        var r = LogitechHidppVendorProtocol.ParseUnified([pct, flags, status, 0])!.Value;
        Assert.Equal((expected, charging, known), (r.Percent, r.Charging, r.PercentKnown));
    }

    [Theory]
    [InlineData(42, 0, 42, false, true)]
    [InlineData(95, 2, 95, true, true)]
    [InlineData(50, 4, 50, true, true)]
    [InlineData(0, 3, 100, true, true)]
    [InlineData(0, 1, 0, true, false)]
    public void Logitech_BatteryStatus(byte pct, byte status, int expected, bool charging, bool known)
    {
        var r = LogitechHidppVendorProtocol.ParseStatus([pct, 0, status])!.Value;
        Assert.Equal((expected, charging, known), (r.Percent, r.Charging, r.PercentKnown));
    }

    [Fact]
    public void Logitech_MatchesOnlyTheLongReportCollectionOfReceivers()
    {
        var p = new LogitechHidppVendorProtocol();
        Assert.True(p.MatchesCollection(0xFF00, 20, 20));
        Assert.False(p.MatchesCollection(0xFF00, 7, 7));
        Assert.False(p.MatchesCollection(0x0001, 20, 20));
        Assert.Contains("c52b", p.Pids);
        Assert.Contains("c548", p.Pids);
        Assert.DoesNotContain("c54e", p.Pids);
    }

    // ---------- platform glue ----------

    [Theory]
    [InlineData(@"\\?\hid#vid_054c&pid_09cc&mi_03#8&1#{4d1e55b2-f16f-11cf-88cb-001111000030}", "054c", "09cc")]
    [InlineData(@"\\?\HID#VID_373B&PID_1085&MI_01&Col05#7&2#{4d1e55b2}", "373b", "1085")]
    [InlineData(@"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&0002054c_pid&0ce6#8&3#{4d1e55b2}", "054c", "0ce6")]
    [InlineData(@"\\?\hid#{00001812-0000-1000-8000-00805f9b34fb}_dev_vid&02046d_pid&b023_rev&0011#9&4", "046d", "b023")]
    public void InterfacePath_UsbAndBluetooth(string path, string vid, string pid)
    {
        Assert.True(HidInterfacePath.TryParse(path, out var v, out var p));
        Assert.Equal((vid, pid), (v, p));
    }

    [Fact]
    public void InterfacePath_WithoutIds_IsRejected()
        => Assert.False(HidInterfacePath.TryParse(@"\\?\hid#converteddevice&col01#5&1", out _, out _));

    [Fact]
    public void NativeCaps_AreReadAtTheirDocumentedOffsets()
    {
        var native = new byte[HidCollectionCaps.NativeSize];
        ushort[] fields = [0x0001, 0xFF00, 20, 21, 91];
        Buffer.BlockCopy(fields, 0, native, 0, 10);
        Assert.Equal(new HidCollectionCaps(0xFF00, 20, 21, 91), HidCollectionCaps.FromNative(native));
    }

    [Fact]
    public void ReportDescriptor_SplitsTopLevelCollections()
    {
        byte[] d =
        [
            0x05, 0x01, 0x09, 0x02, 0xA1, 0x01, 0x85, 0x01,             // mouse, report id 1
            0x09, 0x01, 0xA1, 0x00, 0x75, 0x08, 0x95, 0x05, 0x81, 0x02, 0xC0, 0xC0,
            0x06, 0x02, 0xFF, 0x09, 0x02, 0xA1, 0x01, 0x85, 0x08,       // vendor FF02, report id 8
            0x75, 0x08, 0x95, 0x10, 0x81, 0x02, 0x91, 0x02,
            0x95, 0x5A, 0xB1, 0x02, 0xC0,
        ];
        var c = HidReportDescriptor.Parse(d);
        Assert.Equal(2, c.Count);
        Assert.Equal(new HidCollectionCaps(0x0001, 6, 0, 0), c[0].Caps);
        Assert.Equal((byte)1, Assert.Single(c[0].InputReportIds));
        Assert.Equal(new HidCollectionCaps(0xFF02, 17, 17, 91), c[1].Caps);
        Assert.Equal((byte)8, Assert.Single(c[1].InputReportIds));
    }

    [Fact]
    public void ReportDescriptor_SurvivesTruncatedAndRandomInput()
    {
        var random = new Random(1);
        for (var i = 0; i < 2000; i++)
        {
            var bytes = new byte[random.Next(0, 64)];
            random.NextBytes(bytes);
            _ = HidReportDescriptor.Parse(bytes);
        }
    }

    [Fact]
    public void Hidraw_UeventAndIoctlNumbers()
    {
        Assert.True(LinuxHidrawProvider.TryParseUevent(
            "DRIVER=hid-generic\nHID_ID=0003:0000373B:00001085\nHID_NAME=Compx VXE Dongle\n", out var vid, out var pid, out var name));
        Assert.Equal(("373b", "1085", "Compx VXE Dongle"), (vid, pid, name));
        Assert.False(LinuxHidrawProvider.TryParseUevent("HID_ID=garbage", out _, out _, out _));

        // From linux/hidraw.h: HIDIOCSFEATURE(91) and HIDIOCGFEATURE(91).
        Assert.Equal(0xC05B4806u, (uint)LinuxHidrawProvider.Native.FeatureRequest(0x06, 91));
        Assert.Equal(0xC05B4807u, (uint)LinuxHidrawProvider.Native.FeatureRequest(0x07, 91));
    }

    [Fact]
    public void UdevRules_CoverEveryBrandReadThroughHidraw()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "packaging"))) dir = dir.Parent;
        var rules = File.ReadAllText(Path.Combine(dir!.FullName, "packaging", "linux", "70-traycharge.rules"));
        foreach (var protocol in LinuxHidrawProvider.Protocols)
            foreach (var vid in (protocol.VidTokens ?? []).Append(protocol.VidToken))
                Assert.Contains($"ATTRS{{idVendor}}==\"{vid}\"", rules);
    }
}
