using TrayCharge.Core.Devices;

namespace TrayCharge.Tests;

public sealed class DeviceManagerTests
{
    private sealed class FakeProvider(string name) : IDeviceProvider
    {
        public string Name => name;
        public bool IsSupported => true;
        public Func<CancellationToken, Task<IReadOnlyList<Device>>>? OnPoll { get; set; }
        public int ResetCount { get; private set; }
        public int PollCount { get; private set; }

#pragma warning disable CS0067
        public event Action? HotplugHint;
#pragma warning restore CS0067

        public async Task<IReadOnlyList<Device>> PollAsync(CancellationToken ct)
        {
            PollCount++;
            return OnPoll is not null ? await OnPoll(ct) : [];
        }

        public void Reset() => ResetCount++;
    }

    [Fact]
    public async Task StaleRetention_MarksDisconnected_ThenDropsAfterGrace()
    {
        var now = DateTimeOffset.UtcNow;
        var provider = new FakeProvider("Fake");
        var dev = new Device
        {
            Id = "mouse1",
            Name = "Test Mouse",
            Category = DeviceCategory.Mouse,
            BatteryPct = 80,
            ChargingState = ChargingState.Discharging,
            Source = "Fake"
        };

        var log = new DiagnosticsLog();
        using var mgr = new DeviceManager([provider], log, clock: () => now)
        {
            StaleGracePeriod = TimeSpan.FromMinutes(10)
        };

        provider.OnPoll = _ => Task.FromResult<IReadOnlyList<Device>>([dev]);
        await mgr.PollAllOnceAsync();
        Assert.Single(mgr.GetDevices());
        Assert.True(mgr.GetDevices()[0].IsConnected);

        // Device disappears — should stay as disconnected within grace period
        now = now.AddMinutes(2);
        provider.OnPoll = _ => Task.FromResult<IReadOnlyList<Device>>([]);
        await mgr.PollAllOnceAsync();
        var afterDisconnect = mgr.GetDevices();
        Assert.Single(afterDisconnect);
        Assert.False(afterDisconnect[0].IsConnected);

        // Past grace period — should be dropped
        now = now.AddMinutes(15);
        await mgr.PollAllOnceAsync();
        Assert.Empty(mgr.GetDevices());
    }

    [Fact]
    public async Task SameDeviceFromTwoProviders_IsMerged_RegardlessOfGuessedCategory()
    {
        var a = new FakeProvider("A");
        var b = new FakeProvider("B");
        using var mgr = new DeviceManager([a, b], new DiagnosticsLog());
        b.OnPoll = _ => Task.FromResult<IReadOnlyList<Device>>(
            [new Device { Id = "b1", Name = "MX Master 3", Category = DeviceCategory.Mouse, BatteryPct = 60, VoltageMv = 3900 }]);

        await mgr.PollAllOnceAsync();
        Assert.Equal("b1", Assert.Single(mgr.GetDevices()).Id);

        // The preferred provider answers later: no ghost of the first entry may remain.
        a.OnPoll = _ => Task.FromResult<IReadOnlyList<Device>>(
            [new Device { Id = "a1", Name = "MX Master 3", Category = DeviceCategory.Other }]);
        await mgr.PollAllOnceAsync();
        var merged = Assert.Single(mgr.GetDevices());
        Assert.Equal(("a1", 60, DeviceCategory.Mouse), (merged.Id, merged.BatteryPct, merged.Category));
    }

    [Fact]
    public async Task Watchdog_RestartsHungProvider()
    {
        var provider = new FakeProvider("HungFake");
        var tcs = new TaskCompletionSource();
        var hangFirst = true;

        provider.OnPoll = async ct =>
        {
            if (hangFirst)
            {
                hangFirst = false;
                // Intentionally ignore cancellation token so it hangs past PollTimeout * 3
                await Task.Delay(TimeSpan.FromSeconds(30));
            }
            tcs.TrySetResult();
            return [];
        };

        var log = new DiagnosticsLog();
        using var mgr = new DeviceManager([provider], log)
        {
            PollTimeout = TimeSpan.FromMilliseconds(80),
            WatchdogInterval = TimeSpan.FromMilliseconds(50),
            BasePollMs = 5_000
        };

        mgr.Start();

        var completed = await Task.WhenAny(tcs.Task, Task.Delay(TimeSpan.FromSeconds(3)));
        Assert.Same(tcs.Task, completed);
        Assert.True(provider.ResetCount >= 1);
    }
}
