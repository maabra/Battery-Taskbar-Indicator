using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using TrayCharge.Core.Config;

namespace TrayCharge.App;

/// <summary>
/// Applies the configured window material (Wallpaper Engine-style Mica/acrylic,
/// plain blur, clear, or opaque) to a top-level window.
/// </summary>
/// <remarks>
/// The preference-to-level mapping lives in <see cref="WindowMaterialResolver"/>
/// (Core.Config, unit-tested). On macOS the Acrylic/Blur hints are delivered by
/// Avalonia through a native <c>NSVisualEffectView</c>, so settings and flyout
/// windows get real vibrancy there; the tint brush is drawn over the effect.
/// <para>
/// The tint alpha depends on <see cref="TopLevel.ActualTransparencyLevel"/>,
/// which is only resolved after the window is shown — reading it immediately
/// after setting the hints (as an earlier version did) always saw
/// <c>None</c> and painted an opaque background that hid the blur/vibrancy.
/// We therefore re-apply the background whenever the level changes.
/// </para>
/// </remarks>
public static class MaterialHelper
{
    public static void Apply(Window window, AppearanceConfig a)
    {
        var platform = OperatingSystem.IsMacOS()
            ? MaterialPlatform.Mac
            : OperatingSystem.IsWindows() ? MaterialPlatform.Windows : MaterialPlatform.Linux;

        var hints = WindowMaterialResolver
            .Resolve(a.Material, platform)
            .Select(MapLevel)
            .ToArray();
        window.TransparencyLevelHint = hints;

        UpdateBackground(window, a);
        SubscribeToLevelChanges(window, a);
    }

    // One subscription per window; Apply is called on every flyout open and
    // settings refresh, so re-subscribing would leak handlers otherwise.
    private static readonly ConditionalWeakTable<Window, IDisposable> _levelSubscriptions = new();

    /// <summary>
    /// Avalonia 11.3 exposes no TransparencyLevelChanged event on TopLevel,
    /// so observe the ActualTransparencyLevel property directly. When the
    /// platform settles on a real level after the window is shown, refresh the
    /// tint so vibrancy/Mica is not covered by an opaque fill, then stop.
    /// </summary>
    private static void SubscribeToLevelChanges(Window window, AppearanceConfig a)
    {
        // Replace any pending observer so the latest config wins.
        if (_levelSubscriptions.TryGetValue(window, out var existing))
            existing.Dispose();

        var observer = new LevelObserver(window, a, _levelSubscriptions);
        _levelSubscriptions.Add(window, observer);
        window.GetObservable(TopLevel.ActualTransparencyLevelProperty).Subscribe(observer);
    }

    /// <summary>
    /// Minimal IObserver (the project does not reference System.Reactive):
    /// refreshes the tint whenever the actual level changes and detaches once
    /// the platform has settled on a real (non-None) level.
    /// </summary>
    private sealed class LevelObserver : IObserver<WindowTransparencyLevel>, IDisposable
    {
        private readonly Window _window;
        private readonly AppearanceConfig _config;
        private readonly ConditionalWeakTable<Window, IDisposable> _table;

        public LevelObserver(Window window, AppearanceConfig config, ConditionalWeakTable<Window, IDisposable> table)
        {
            _window = window;
            _config = config;
            _table = table;
        }

        public void OnNext(WindowTransparencyLevel value)
        {
            MaterialHelper.UpdateBackground(_window, _config);
            if (value != WindowTransparencyLevel.None)
                Dispose();
        }

        public void OnError(Exception error) => Dispose();

        public void OnCompleted() => Dispose();

        public void Dispose()
        {
            if (_table.TryGetValue(_window, out var existing) && ReferenceEquals(existing, this))
                _table.Remove(_window);
        }
    }

    /// <summary>
    /// Sets the tint overlay brush using the window's current actual
    /// transparency level. Public-ish helper so the change handler and the
    /// initial apply share one code path.
    /// </summary>
    internal static void UpdateBackground(Window window, AppearanceConfig a)
    {
        var baseColor = Color.TryParse(a.TintColor, out var c) ? c : Color.Parse("#12141A");
        var actual = MapRequest(window.ActualTransparencyLevel);
        var alpha = WindowMaterialResolver.ComputeTintAlpha(a.Material, actual, a.TintOpacity);
        window.Background = new SolidColorBrush(Color.FromArgb(alpha, baseColor.R, baseColor.G, baseColor.B));
    }

    // WindowTransparencyLevel is a readonly record struct in Avalonia 11.3
    // (not an enum), so these mappings use equality chains, not switch patterns.
    private static WindowTransparencyLevel MapLevel(TransparencyRequest request) => request switch
    {
        TransparencyRequest.Mica => WindowTransparencyLevel.Mica,
        TransparencyRequest.Acrylic => WindowTransparencyLevel.AcrylicBlur,
        TransparencyRequest.Blur => WindowTransparencyLevel.Blur,
        TransparencyRequest.Transparent => WindowTransparencyLevel.Transparent,
        _ => WindowTransparencyLevel.None
    };

    private static TransparencyRequest MapRequest(WindowTransparencyLevel level)
    {
        if (level == WindowTransparencyLevel.Mica) return TransparencyRequest.Mica;
        if (level == WindowTransparencyLevel.AcrylicBlur) return TransparencyRequest.Acrylic;
        if (level == WindowTransparencyLevel.Blur) return TransparencyRequest.Blur;
        if (level == WindowTransparencyLevel.Transparent) return TransparencyRequest.Transparent;
        return TransparencyRequest.None;
    }
}
