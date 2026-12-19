using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;
using SkiaSharp;
using TrayCharge.Core.Config;
using TrayCharge.Core.Devices;
using TrayCharge.Core.Tray;

namespace TrayCharge.App;

public sealed class TrayController : IDisposable
{
    private readonly AppController _controller;
    private readonly IconRenderer _renderer = new();
    private readonly Action _openSettings;
    private readonly Action _toggleFlyout;
    private readonly Action _quit;

    private readonly List<TraySlot> _slots = new();
    private readonly Dictionary<string, SKBitmap?> _iconCache = new(StringComparer.Ordinal);
    private string _lastGroupSignature = "";
    private int _carouselIndex;
    private double _pulsePhase;
    private string? _subtleAlertPrefix;
    private DateTimeOffset _subtleAlertUntil;

    private readonly DispatcherTimer _carouselTimer;
    private readonly DispatcherTimer _pulseTimer;
#if WINDOWS
    private readonly TrayCharge.Devices.Windows.WindowsShellWatcher? _shellWatcher;
#endif
    private readonly StatusNotifierWatcherMonitor? _watcherMonitor;

    public TrayController(
        AppController controller,
        Action openSettings,
        Action toggleFlyout,
        Action quit)
    {
        _controller = controller;
        _openSettings = openSettings;
        _toggleFlyout = toggleFlyout;
        _quit = quit;

        _carouselTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _carouselTimer.Tick += (_, _) =>
        {
            _carouselIndex++;
            UpdateIconsOnly();
        };

        // <= 2 fps pulse timer, only runs when AnimateCharging is on and a device is charging
        _pulseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(550) };
        _pulseTimer.Tick += (_, _) =>
        {
            _pulsePhase = (_pulsePhase + 0.25) % 1.0;
            UpdateIconsOnly();
        };

        _controller.DevicesUpdated += _ => Dispatcher.UIThread.Post(Refresh);
        _controller.ConfigChanged += () => Dispatcher.UIThread.Post(Refresh);

#if WINDOWS
        try
        {
            _shellWatcher = new TrayCharge.Devices.Windows.WindowsShellWatcher();
            _shellWatcher.ShellRestarted += () => Dispatcher.UIThread.Post(() =>
            {
                _lastGroupSignature = "";
                Refresh();
            });
        }
        catch (Exception ex)
        {
            _controller.Log.Warn("ShellWatcher", $"Tray recovery watcher unavailable: {ex.Message}");
        }
#endif

        // Linux: re-export tray icons when the panel/shell (StatusNotifierWatcher) restarts,
        // which otherwise leaves the tray icons missing until the next settings change.
        if (OperatingSystem.IsLinux())
        {
            _watcherMonitor = new StatusNotifierWatcherMonitor();
            _watcherMonitor.WatcherRestarted += () => Dispatcher.UIThread.Post(() =>
            {
                _lastGroupSignature = "";
                Refresh();
            });
            _watcherMonitor.Start();
        }

        if (Application.Current?.PlatformSettings is { } ps)
            ps.ColorValuesChanged += (_, _) => Dispatcher.UIThread.Post(Refresh);
    }

    public void ShowSubtleAlertPrefix(string prefix)
    {
        _subtleAlertPrefix = prefix;
        _subtleAlertUntil = DateTimeOffset.UtcNow.AddSeconds(12);
        Dispatcher.UIThread.Post(() => UpdateIconsOnly());
    }

    public void Refresh()
    {
        if (Application.Current is null) return;

        var devices = _controller.GetVisibleDevices();
        var groups = _controller.GetEffectiveGroups(devices);

        // Hide icons in fullscreen if configured
        var hideAll = _controller.IsFullscreen && _controller.Config.Appearance.Rules.HideIconsInFullscreen;
        var sig = hideAll ? "HIDDEN" : string.Join("|", groups.Select(g => $"{g.Id}:{g.Name}:{g.Layout}:{g.Style}:{string.Join(",", g.DeviceIds)}"));

        if (sig != _lastGroupSignature)
        {
            _lastGroupSignature = sig;
            RebuildIcons(hideAll ? [] : groups, devices);
        }
        else
        {
            UpdateIconsOnly(devices, groups);
        }

        // Only run carousel timer when at least one Carousel group exists
        var hasCarousel = !hideAll && groups.Any(g => g.Layout == GroupLayout.Carousel && g.DeviceIds.Count > 1);
        if (hasCarousel && !_carouselTimer.IsEnabled) _carouselTimer.Start();
        else if (!hasCarousel && _carouselTimer.IsEnabled) _carouselTimer.Stop();

        // Only run charging pulse timer when AnimateCharging is on and something is charging
        var anyCharging = !hideAll && _controller.Config.Appearance.AnimateCharging &&
                          devices.Any(d => d.IsConnected && d.ChargingState == ChargingState.Charging);
        if (anyCharging && !_pulseTimer.IsEnabled) _pulseTimer.Start();
        else if (!anyCharging && _pulseTimer.IsEnabled) { _pulseTimer.Stop(); _pulsePhase = 0; }
    }

    private void RebuildIcons(IReadOnlyList<TrayGroup> groups, IReadOnlyList<Device> devices)
    {
        if (Application.Current is null) return;

        foreach (var slot in _slots) slot.Dispose();
        _slots.Clear();

        var icons = new TrayIcons();
        var sizePx = GetTrayIconSizePx();
        var darkTaskbar = IsDarkTaskbar();

        if (groups.Count == 0 && !(_controller.IsFullscreen && _controller.Config.Appearance.Rules.HideIconsInFullscreen))
        {
            // Keep one placeholder icon so the user can always reach Settings/Quit
            var placeholder = new TrayGroup { Id = "placeholder", Name = "TrayCharge", Layout = GroupLayout.Single };
            groups = [placeholder];
        }

        foreach (var grp in groups)
        {
            var groupDevices = ResolveGroupDevices(grp, devices);
            var customBmp = LoadCustomIconCached(ResolveCustomIconPath(grp, groupDevices));
            var png = _renderer.RenderPng(grp, groupDevices, GetEffectiveAppearance(), sizePx, darkTaskbar, _carouselIndex, customBmp, _pulsePhase, grp.ShowPercent);
            var winIcon = CreateWindowIcon(png);

            var ti = new TrayIcon
            {
                Icon = winIcon,
                ToolTipText = BuildTooltip(groupDevices),
                Menu = BuildContextMenu()
            };
            ti.Clicked += (_, _) => _toggleFlyout();

            icons.Add(ti);
            _slots.Add(new TraySlot(grp, ti));
        }

        TrayIcon.SetIcons(Application.Current, icons);
    }

    private void UpdateIconsOnly(IReadOnlyList<Device>? devices = null, IReadOnlyList<TrayGroup>? groups = null)
    {
        devices ??= _controller.GetVisibleDevices();
        var sizePx = GetTrayIconSizePx();
        var darkTaskbar = IsDarkTaskbar();
        var app = GetEffectiveAppearance();

        foreach (var slot in _slots)
        {
            var groupDevices = ResolveGroupDevices(slot.Group, devices);
            var customBmp = LoadCustomIconCached(ResolveCustomIconPath(slot.Group, groupDevices));
            var png = _renderer.RenderPng(slot.Group, groupDevices, app, sizePx, darkTaskbar, _carouselIndex, customBmp, _pulsePhase, slot.Group.ShowPercent);
            slot.TrayIcon.Icon = CreateWindowIcon(png);
            slot.TrayIcon.ToolTipText = BuildTooltip(groupDevices);
        }
    }

    private AppearanceConfig GetEffectiveAppearance()
    {
        var a = _controller.Config.Appearance;
        var opacity = a.StateOpacity;
        if (_controller.IsFullscreen && a.Rules.DimInFullscreen)
            opacity = Math.Min(opacity, 0.45);
        if (_controller.IsForegroundMaximized)
            opacity = Math.Min(opacity, a.Rules.MaximizedOpacity);

        if (opacity < a.StateOpacity)
        {
            var copy = ConfigStore.Clone(_controller.Config).Appearance;
            copy.StateOpacity = opacity;
            return copy;
        }
        return a;
    }

    private string BuildTooltip(IReadOnlyList<Device> devices)
    {
        var prefix = (_subtleAlertPrefix is not null && DateTimeOffset.UtcNow < _subtleAlertUntil)
            ? _subtleAlertPrefix
            : null;
        return devices.Count == 0
            ? (prefix ?? "TrayCharge — no devices detected")
            : TooltipBuilder.Build(devices, prefix);
    }

    private NativeMenu BuildContextMenu()
    {
        var menu = new NativeMenu();

        var openItem = new NativeMenuItem("Open Settings");
        openItem.Click += (_, _) => _openSettings();
        menu.Add(openItem);

        var refreshItem = new NativeMenuItem("Force Refresh");
        refreshItem.Click += (_, _) => _controller.DeviceManager.ForceRefresh();
        menu.Add(refreshItem);

        var pauseItem = new NativeMenuItem(_controller.DeviceManager.IsPaused ? "Resume Monitoring" : "Pause Monitoring");
        pauseItem.Click += (_, _) =>
        {
            if (_controller.DeviceManager.IsPaused) _controller.DeviceManager.Resume();
            else _controller.DeviceManager.Pause();
            _lastGroupSignature = ""; // force menu rebuild
            Refresh();
        };
        menu.Add(pauseItem);

        var themesSub = new NativeMenu();
        foreach (var theme in ThemeLibrary.BuiltIns.Concat(ThemeLibrary.LoadCustom(_controller.Paths.ThemesDir)))
        {
            var picked = theme;
            var pItem = new NativeMenuItem(picked.Name);
            pItem.Click += (_, _) =>
            {
                _controller.PushUndoSnapshot();
                ThemeLibrary.Apply(_controller.Config, picked);
                _controller.ApplyConfigLive();
            };
            themesSub.Add(pItem);
        }
        menu.Add(new NativeMenuItem("Themes") { Menu = themesSub });

        menu.Add(new NativeMenuItemSeparator());

        var quitItem = new NativeMenuItem("Quit");
        quitItem.Click += (_, _) => _quit();
        menu.Add(quitItem);

        return menu;
    }

    private static List<Device> ResolveGroupDevices(TrayGroup grp, IReadOnlyList<Device> all)
    {
        if (grp.DeviceIds.Count == 0) return [];
        var map = all.ToDictionary(d => d.Id, StringComparer.Ordinal);
        return grp.DeviceIds.Where(map.ContainsKey).Select(id => map[id]).ToList();
    }

    private string? ResolveCustomIconPath(TrayGroup group, IReadOnlyList<Device> devices)
    {
        if (!string.IsNullOrWhiteSpace(group.CustomIconPath)) return group.CustomIconPath;
        if (devices.Count == 1 && _controller.Config.Devices.TryGetValue(devices[0].Id, out var settings))
            return settings.CustomIconPath;
        return null;
    }

    private SKBitmap? LoadCustomIconCached(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        if (_iconCache.TryGetValue(path, out var cached)) return cached;
        var bmp = CustomIconLoader.TryLoad(path, _controller.Log, out var repair);
        if (repair is not null) _controller.RepairMessages.Add(repair);
        _iconCache[path] = bmp;
        return bmp;
    }

    private static WindowIcon CreateWindowIcon(byte[] png)
    {
        using var ms = new MemoryStream(png);
        return new WindowIcon(ms);
    }

    private static int GetTrayIconSizePx()
    {
        try
        {
            if (Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime lt)
            {
                var scale = lt.MainWindow?.Screens.Primary?.Scaling ?? 1.0;
                return DpiSizes.PickForScaling(scale);
            }
        }
        catch { }
        return 32;
    }

    private bool IsDarkTaskbar()
    {
        if (!_controller.Config.Appearance.Rules.FollowOsTheme) return true;
        try
        {
            var variant = Application.Current?.PlatformSettings?.GetColorValues().ThemeVariant;
            if (variant == PlatformThemeVariant.Light) return false;
        }
        catch { }
        return true;
    }

    public void Dispose()
    {
        _carouselTimer.Stop();
        _pulseTimer.Stop();
#if WINDOWS
        _shellWatcher?.Dispose();
#endif
        _watcherMonitor?.Dispose();
        foreach (var s in _slots) s.Dispose();
        _slots.Clear();
        foreach (var bmp in _iconCache.Values) bmp?.Dispose();
        _iconCache.Clear();
    }

    private sealed class TraySlot(TrayGroup group, TrayIcon trayIcon) : IDisposable
    {
        public TrayGroup Group { get; } = group;
        public TrayIcon TrayIcon { get; } = trayIcon;
        public void Dispose() => TrayIcon.Dispose();
    }
}
