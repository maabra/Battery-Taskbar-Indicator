using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Threading;
using SkiaSharp;
using TrayCharge.Core.Config;
using TrayCharge.Core.Devices;
using TrayCharge.Core.Safety;
using TrayCharge.Core.Tray;

namespace TrayCharge.App;

/// <summary>
/// Keeps the tray icons, their tooltips and menus in step with the devices and settings. An icon
/// is only created or removed when the set of groups changes; everything else updates in place,
/// so that the icons do not flicker or lose their position.
/// </summary>
public sealed class TrayController : IDisposable
{
    private const int MaxMenuDevices = 10;
    private const int LongTooltipLength = 600;
    private static readonly TimeSpan SubtleAlertTime = TimeSpan.FromSeconds(12);

    private readonly AppController _controller;
    private readonly IconRenderer _renderer = new();
    private readonly Action _openSettings;
    private readonly Action _toggleFlyout;
    private readonly Action _quit;

    private readonly List<TraySlot> _slots = [];
    private readonly Dictionary<(string Path, DateTime Modified), SKBitmap?> _iconCache = [];
    private IReadOnlyList<Device> _devices = [];
    private int _carouselIndex;
    private double _pulsePhase;
    private string? _subtleAlert;
    private bool _disposed;

    private readonly DispatcherTimer _carouselTimer;
    private readonly DispatcherTimer _pulseTimer;
    private readonly DispatcherTimer _subtleAlertTimer;
    private readonly DispatcherTimer _muteTimer;
#if WINDOWS
    private readonly TrayCharge.Devices.Windows.WindowsShellWatcher? _shellWatcher;
#endif
    private readonly StatusNotifierWatcherMonitor? _watcherMonitor;

    public TrayController(AppController controller, Action openSettings, Action toggleFlyout, Action quit)
    {
        _controller = controller;
        _openSettings = openSettings;
        _toggleFlyout = toggleFlyout;
        _quit = quit;

        _carouselTimer = MakeTimer(TimeSpan.FromSeconds(3), () =>
        {
            _carouselIndex++;
            UpdateIcons();
        });
        // At most two frames per second, and only while something is charging.
        _pulseTimer = MakeTimer(TimeSpan.FromMilliseconds(550), () =>
        {
            _pulsePhase = (_pulsePhase + 0.25) % 1.0;
            UpdateIcons();
        });
        _subtleAlertTimer = MakeTimer(SubtleAlertTime, () =>
        {
            _subtleAlertTimer!.Stop();
            _subtleAlert = null;
            UpdateIcons();
        });
        _muteTimer = MakeTimer(TimeSpan.FromMinutes(1), Refresh);

        _controller.DevicesUpdated += PostRefresh;
        _controller.ConfigChanged += PostRefresh;
        _controller.ContextChanged += PostRefresh;
        _controller.MuteChanged += PostRefresh;

#if WINDOWS
        try
        {
            _shellWatcher = new TrayCharge.Devices.Windows.WindowsShellWatcher();
            _shellWatcher.ShellRestarted += PostRecreate;
        }
        catch (Exception ex)
        {
            _controller.Log.Warn("ShellWatcher", $"Tray recovery watcher unavailable: {ex.Message}");
        }
#endif

        // Export the icons again when the panel or shell (StatusNotifierWatcher) restarts.
        if (OperatingSystem.IsLinux())
        {
            _watcherMonitor = new StatusNotifierWatcherMonitor();
            _watcherMonitor.WatcherRestarted += PostRecreate;
            _watcherMonitor.Start();
        }

        if (Application.Current?.PlatformSettings is { } settings)
            settings.ColorValuesChanged += (_, _) => PostRefresh();
    }

    private static DispatcherTimer MakeTimer(TimeSpan interval, Action tick)
    {
        var timer = new DispatcherTimer { Interval = interval };
        timer.Tick += (_, _) => tick();
        return timer;
    }

    private void PostRefresh() => Dispatcher.UIThread.Post(Refresh);

    private void PostRecreate() => Dispatcher.UIThread.Post(() =>
    {
        ClearSlots();
        Refresh();
    });

    /// <summary>Puts a held-back alert at the top of the tooltips for a moment.</summary>
    public void ShowSubtleAlertPrefix(string text) => Dispatcher.UIThread.Post(() =>
    {
        _subtleAlert = text;
        _subtleAlertTimer.Stop();
        _subtleAlertTimer.Start();
        UpdateIcons();
    });

    public void Refresh()
    {
        if (_disposed || Application.Current is null) return;

        _devices = _controller.GetVisibleDevices();
        IReadOnlyList<TrayGroup> groups = _controller.GetEffectiveGroups(_devices);
        if (_controller.IsFullscreen && _controller.Config.Appearance.Rules.HideIconsInFullscreen)
            groups = [];
        else if (groups.Count == 0)
            groups = [new TrayGroup { Id = "placeholder", Name = "TrayCharge" }]; // the way to Settings and Quit

        if (_slots.Select(s => s.Group.Id).SequenceEqual(groups.Select(g => g.Id)))
        {
            for (var i = 0; i < groups.Count; i++) _slots[i].Group = groups[i];
        }
        else
        {
            RecreateSlots(groups);
        }

        UpdateIcons();
        UpdateMenus();

        SetRunning(_carouselTimer, groups.Any(g => g.Layout == GroupLayout.Carousel && g.DeviceIds.Count > 1));
        SetRunning(_muteTimer, _controller.IsMuted); // notices when the mute runs out
        var animate = groups.Count > 0 && _controller.Config.Appearance.AnimateCharging &&
                      _devices.Any(d => d.IsConnected && d.ChargingState == ChargingState.Charging);
        if (!animate) _pulsePhase = 0;
        SetRunning(_pulseTimer, animate);
    }

    private static void SetRunning(DispatcherTimer timer, bool run)
    {
        if (timer.IsEnabled != run) timer.IsEnabled = run;
    }

    private void RecreateSlots(IReadOnlyList<TrayGroup> groups)
    {
        ClearSlots();
        var icons = new TrayIcons();
        foreach (var group in groups)
        {
            var icon = new TrayIcon();
            icon.Clicked += (_, _) => _toggleFlyout();
            icons.Add(icon);
            _slots.Add(new TraySlot(group, icon));
        }
        // Fill them in before they become visible.
        UpdateIcons();
        UpdateMenus();
        TrayIcon.SetIcons(Application.Current!, icons);
    }

    private void ClearSlots()
    {
        foreach (var slot in _slots) slot.Icon.Dispose();
        _slots.Clear();
    }

    private void UpdateIcons()
    {
        if (_disposed) return;
        var size = GetTrayIconSizePx();
        var dark = IsDarkTaskbar();
        var appearance = GetEffectiveAppearance();

        foreach (var slot in _slots)
        {
            var devices = ResolveDevices(slot.Group);
            var custom = LoadCustomIcon(ResolveCustomIconPath(slot.Group, devices));
            var png = _renderer.RenderPng(slot.Group, devices, appearance, size, dark, _carouselIndex, custom, _pulsePhase, slot.Group.ShowPercent);
            if (slot.Png is null || !png.AsSpan().SequenceEqual(slot.Png))
            {
                slot.Png = png;
                using var stream = new MemoryStream(png);
                slot.Icon.Icon = new WindowIcon(stream);
            }

            var tooltip = BuildTooltip(devices);
            if (slot.Icon.ToolTipText != tooltip) slot.Icon.ToolTipText = tooltip;
        }
    }

    private AppearanceConfig GetEffectiveAppearance()
    {
        var a = _controller.Config.Appearance;
        var opacity = a.StateOpacity;
        if (_controller.IsFullscreen && a.Rules.DimInFullscreen) opacity = Math.Min(opacity, 0.45);
        if (_controller.IsForegroundMaximized) opacity = Math.Min(opacity, a.Rules.MaximizedOpacity);
        if (opacity >= a.StateOpacity) return a;

        var dimmed = ConfigStore.Clone(_controller.Config).Appearance;
        dimmed.StateOpacity = opacity;
        return dimmed;
    }

    private string BuildTooltip(IReadOnlyList<Device> devices)
    {
        if (devices.Count == 0)
            return _subtleAlert ?? (_devices.Count == 0 ? "TrayCharge: no devices found" : "TrayCharge");
        return TooltipBuilder.Build(devices, _subtleAlert,
            d => _controller.History.Estimate(d) is { } e ? BatteryHistory.Format(e) : null,
            OperatingSystem.IsWindows() ? TooltipBuilder.WindowsMaxLength : LongTooltipLength);
    }

    // ---------- menu ----------

    private void UpdateMenus()
    {
        var deviceLines = _devices.Where(d => d.IsConnected).Take(MaxMenuDevices)
            .Select(d => $"{d.DisplayName}: {Ui.LevelText(d)}{(d.ChargingState == ChargingState.Charging ? ", charging" : "")}")
            .ToList();
        // The folder's timestamp changes when a theme is added, renamed or deleted.
        var themesStamp = Directory.Exists(_controller.Paths.ThemesDir) ? Directory.GetLastWriteTimeUtc(_controller.Paths.ThemesDir) : default;
        var signature = string.Join('\n', [.. deviceLines, $"{_controller.DeviceManager.IsPaused} {_controller.IsMuted} {themesStamp:O} {_controller.Config.Appearance.ThemeId}"]);
        if (_slots.All(s => s.MenuSignature == signature)) return;

        var themes = ThemeLibrary.BuiltIns.Concat(ThemeLibrary.LoadCustom(_controller.Paths.ThemesDir)).ToList();
        foreach (var slot in _slots)
        {
            slot.MenuSignature = signature;
            slot.Icon.Menu = BuildMenu(deviceLines, themes);
        }
    }

    private NativeMenu BuildMenu(IReadOnlyList<string> deviceLines, IReadOnlyList<UserTheme> themes)
    {
        var menu = new NativeMenu();
        void Add(NativeMenu target, string text, Action action, bool isChecked = false)
        {
            var item = new NativeMenuItem(text);
            if (isChecked)
            {
                item.ToggleType = NativeMenuItemToggleType.Radio;
                item.IsChecked = true;
            }
            item.Click += (_, _) => action();
            target.Add(item);
        }

        foreach (var line in deviceLines) menu.Add(new NativeMenuItem(line) { IsEnabled = false });
        if (deviceLines.Count > 0) menu.Add(new NativeMenuItemSeparator());

        // Some Linux panels only ever open the menu, so the flyout needs an entry here too.
        Add(menu, "Show battery panel", _toggleFlyout);
        Add(menu, "Settings…", _openSettings);
        menu.Add(new NativeMenuItemSeparator());

        var paused = _controller.DeviceManager.IsPaused;
        if (!paused) Add(menu, "Refresh now", () => _controller.DeviceManager.ForceRefresh());
        Add(menu, paused ? "Resume monitoring" : "Pause monitoring", () =>
        {
            if (paused) _controller.DeviceManager.Resume();
            else _controller.DeviceManager.Pause();
            Refresh();
        });
        var muted = _controller.IsMuted;
        Add(menu, muted ? "Unmute alerts" : "Mute alerts for 1 hour", () => _controller.Mute(muted ? null : TimeSpan.FromHours(1)));

        var themesMenu = new NativeMenu();
        foreach (var theme in themes)
        {
            Add(themesMenu, theme.Name, () => _controller.Edit(config => ThemeLibrary.Apply(config, theme)), isChecked: theme.Id == _controller.Config.Appearance.ThemeId);
        }
        menu.Add(new NativeMenuItem("Themes") { Menu = themesMenu });

        menu.Add(new NativeMenuItemSeparator());
        Add(menu, "Quit", _quit);
        return menu;
    }

    // ---------- helpers ----------

    private List<Device> ResolveDevices(TrayGroup group)
        => group.DeviceIds.Select(id => _devices.FirstOrDefault(d => d.Id == id)).OfType<Device>().ToList();

    private string? ResolveCustomIconPath(TrayGroup group, IReadOnlyList<Device> devices)
    {
        if (!string.IsNullOrWhiteSpace(group.CustomIconPath)) return group.CustomIconPath;
        if (devices.Count == 1 && _controller.Config.Devices.TryGetValue(devices[0].Id, out var settings))
            return settings.CustomIconPath;
        return null;
    }

    private SKBitmap? LoadCustomIcon(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var key = (path, File.GetLastWriteTimeUtc(path)); // picks up an edited file
        if (_iconCache.TryGetValue(key, out var cached)) return cached;
        var bitmap = CustomIconLoader.TryLoad(path, _controller.Log, out var repair);
        if (repair is not null) _controller.AddRepairMessages([repair]);
        return _iconCache[key] = bitmap;
    }

    private static int GetTrayIconSizePx()
    {
        var window = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
        try
        {
            return DpiSizes.PickForScaling(window?.Screens.Primary?.Scaling ?? 1.0);
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException)
        {
            return 32; // the window is closing
        }
    }

    private bool IsDarkTaskbar()
        => !_controller.Config.Appearance.Rules.FollowOsTheme ||
           Application.Current?.PlatformSettings?.GetColorValues().ThemeVariant != PlatformThemeVariant.Light;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _controller.DevicesUpdated -= PostRefresh;
        _controller.ConfigChanged -= PostRefresh;
        _controller.ContextChanged -= PostRefresh;
        _controller.MuteChanged -= PostRefresh;
        foreach (var timer in new[] { _carouselTimer, _pulseTimer, _subtleAlertTimer, _muteTimer }) timer.Stop();
#if WINDOWS
        _shellWatcher?.Dispose();
#endif
        _watcherMonitor?.Dispose();
        ClearSlots();
        foreach (var bitmap in _iconCache.Values) bitmap?.Dispose();
        _iconCache.Clear();
    }

    private sealed class TraySlot(TrayGroup group, TrayIcon icon)
    {
        public TrayGroup Group { get; set; } = group;
        public TrayIcon Icon { get; } = icon;
        public byte[]? Png { get; set; }
        public string? MenuSignature { get; set; }
    }
}
