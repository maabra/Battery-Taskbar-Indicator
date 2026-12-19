using System.Runtime.InteropServices;

namespace TrayCharge.Core.Devices;

/// <summary>
/// One on-screen window as reported by <c>CGWindowListCopyWindowInfo</c>, reduced to the
/// fields the classifier needs. Pure data so the classification logic is unit-testable.
/// </summary>
/// <param name="OwnerPid">Process id of the app that owns the window (0 when macOS
/// withholds owner information, e.g. without Screen Recording permission).</param>
/// <param name="Layer">Window level; 0 is the normal application window layer.</param>
/// <param name="Alpha">Window opacity, 0..1.</param>
public readonly record struct WindowInfo(int OwnerPid, int X, int Y, int Width, int Height, int Layer, double Alpha);

/// <summary>
/// Detects whether the frontmost macOS application is in native full screen or has a
/// zoomed (maximized) window, so the existing tray hide/dim rules and flyout opacity
/// rules apply on macOS just like on Windows/Linux.
/// </summary>
/// <remarks>
/// <para>
/// Detection strategy (no private APIs, no extra permissions):
/// <list type="number">
/// <item>Read the frontmost application's pid via <c>NSWorkspace.frontmostApplication</c>.</item>
/// <item>Enumerate on-screen windows via <c>CGWindowListCopyWindowInfo</c> and keep the
/// normal-layer (0), visible windows owned by that pid.</item>
/// <item>The largest candidate that covers the whole main display is treated as native
/// full screen; one that covers at least 90% of the display but not all of it (the
/// ~25pt menu bar stays visible when zoomed) counts as maximized.</item>
/// </list>
/// </para>
/// <para>
/// This is intentionally conservative: on recent macOS versions window owner information
/// can be withheld without Screen Recording permission, in which case no candidate windows
/// are found and the probe reports <c>null</c> ("unknown"). Callers must keep their last
/// known state instead of treating unknown as "not fullscreen" — the same contract the
/// Linux EWMH probe uses. All results are cached briefly because the probe runs on a
/// polling loop.
/// </para>
/// </remarks>
public static class MacContextProbe
{
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromMilliseconds(1500);
    private static (bool? Fullscreen, bool? Maximized, DateTime At)? _cache;
    private static long _failureLogged;

    /// <summary>Optional diagnostics sink; failures are reported once per process.</summary>
    public static DiagnosticsLog? Diagnostics { get; set; }

    /// <summary>
    /// True when the frontmost app's largest window exactly covers the main display
    /// (native full screen), false when it is known not to be, and null when the state
    /// cannot be determined (not macOS, no window server access, owner info withheld).
    /// </summary>
    public static bool? IsFullscreenActive()
    {
        var (fullscreen, _, _) = Query();
        return fullscreen;
    }

    /// <summary>
    /// True when the frontmost app's largest window covers at least 90% of the main
    /// display without being full screen (zoomed window), false when known not to be,
    /// and null when the state cannot be determined (see <see cref="IsFullscreenActive"/>).
    /// </summary>
    public static bool? IsForegroundMaximized()
    {
        var (_, maximized, _) = Query();
        return maximized;
    }

    private static (bool? Fullscreen, bool? Maximized, DateTime At) Query()
    {
        var now = DateTime.UtcNow;
        if (_cache is { } cached && now - cached.At < CacheLifetime)
            return cached;

        var result = ProbeNow();
        _cache = (result.Fullscreen, result.Maximized, now);
        return (result.Fullscreen, result.Maximized, now);
    }

    private static (bool? Fullscreen, bool? Maximized) ProbeNow()
    {
        if (!OperatingSystem.IsMacOS()) return (null, null);

        try
        {
            var display = MacCoreGraphics.MainDisplayID();
            var width = checked((int)MacCoreGraphics.DisplayPixelsWide(display));
            var height = checked((int)MacCoreGraphics.DisplayPixelsHigh(display));
            if (width <= 0 || height <= 0) return (null, null);

            var frontmostPid = FrontmostApplicationPid();
            if (frontmostPid <= 0) return (null, null);

            var windows = MacCoreGraphics.CopyOnScreenWindowInfos();
            return ClassifyWindowState(windows, frontmostPid, width, height);
        }
        catch (Exception ex)
        {
            if (Interlocked.Exchange(ref _failureLogged, 1) == 0)
                Diagnostics?.Info("MacContextProbe", $"Window-state probe unavailable ({ex.GetType().Name}: {ex.Message}); keeping last known state.");
            return (null, null);
        }
    }

    /// <summary>
    /// Classifies the foreground window state from an on-screen window list. Pure and
    /// unit-testable; see the class remarks for the full-screen/zoomed heuristics.
    /// </summary>
    public static (bool? Fullscreen, bool? Maximized) ClassifyWindowState(
        IReadOnlyList<WindowInfo> windows, int frontmostPid, int screenWidth, int screenHeight)
    {
        if (screenWidth <= 0 || screenHeight <= 0) return (null, null);

        WindowInfo? largest = null;
        var largestArea = 0L;
        foreach (var window in windows)
        {
            // Owner info can be withheld by macOS; without a pid we cannot attribute
            // windows, so treat a 0-pid window as unusable rather than guessing.
            if (window.OwnerPid != frontmostPid || frontmostPid <= 0) continue;
            if (window.Layer != 0) continue;                     // panels/overlays are separate layers
            if (window.Alpha <= 0.2) continue;                   // invisible or fade-out windows
            if (window.Width <= 0 || window.Height <= 0) continue;

            var area = (long)window.Width * window.Height;
            if (area > largestArea)
            {
                largestArea = area;
                largest = window;
            }
        }

        if (largest is null) return (null, null); // no attributable windows -> unknown

        // Native full screen: the window covers the whole display (menu bar hidden).
        if (largest.Value.Width >= screenWidth && largest.Value.Height >= screenHeight)
            return (true, false);

        // Zoomed/maximized: nearly full display but the menu bar strip remains visible.
        var coverage = largestArea / ((double)screenWidth * screenHeight);
        return coverage >= 0.9 ? (false, true) : (false, false);
    }

    /// <summary>Frontmost application pid via NSWorkspace; 0 when unavailable.</summary>
    private static int FrontmostApplicationPid()
    {
        var workspace = MacObjC.Send(MacObjC.Class("NSWorkspace"), MacObjC.Sel("sharedWorkspace"));
        if (workspace == IntPtr.Zero) return 0;
        var app = MacObjC.Send(workspace, MacObjC.Sel("frontmostApplication"));
        if (app == IntPtr.Zero) return 0;
        var pid = MacObjC.SendInt(app, MacObjC.Sel("processIdentifier"));
        return pid is < 0 or > int.MaxValue ? 0 : (int)pid;
    }

    /// <summary>Resets the result cache (tests and diagnostics refresh).</summary>
    internal static void InvalidateCache() => _cache = null;
}

/// <summary>
/// CoreFoundation/CoreGraphics entry points used by <see cref="MacContextProbe"/>.
/// All calls are guarded by <see cref="OperatingSystem.IsMacOS"/> in the caller and
/// failures degrade to "unknown"; this never runs on other platforms.
/// </summary>
internal static partial class MacCoreGraphics
{
    private const uint KCFStringEncodingUTF8 = 0x08000100;
    private const int KCFNumberSInt32Type = 3;
    private const int KCFNumberFloat64Type = 13;

    // kCGWindowListOptionOnScreenOnly | kCGWindowListExcludeDesktopElements, kCGNullWindowID.
    private const int WindowListOptionOnScreenOnly = 1 << 0;
    private const int WindowListOptionExcludeDesktopElements = 1 << 22;

    [LibraryImport("__Internal", EntryPoint = "CGWindowListCopyWindowInfo")]
    private static partial IntPtr CopyWindowInfo(int option, uint windowId);

    [LibraryImport("__Internal", EntryPoint = "CFArrayGetCount")]
    private static partial long ArrayCount(IntPtr array);

    [LibraryImport("__Internal", EntryPoint = "CFArrayGetValueAtIndex")]
    private static partial IntPtr ArrayValueAtIndex(IntPtr array, long index);

    [LibraryImport("__Internal", EntryPoint = "CFDictionaryGetValue")]
    private static partial IntPtr DictGetValue(IntPtr dict, IntPtr key);

    [LibraryImport("__Internal", EntryPoint = "CFStringCreateWithCString")]
    private static partial IntPtr StringCreateWithCString(IntPtr alloc, [MarshalAs(UnmanagedType.LPStr)] string value, uint encoding);

    [LibraryImport("__Internal", EntryPoint = "CFNumberGetValue")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static partial bool NumberGetValue32(IntPtr number, int type, out int value);

    [LibraryImport("__Internal", EntryPoint = "CFNumberGetValue")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static partial bool NumberGetValue64(IntPtr number, int type, out double value);

    [LibraryImport("__Internal", EntryPoint = "CFRelease")]
    private static partial void Release(IntPtr obj);

    // Constant window-dictionary keys, created once and intentionally never released.
    private static readonly IntPtr KeyOwnerPid = CreateString("kCGWindowOwnerPID");
    private static readonly IntPtr KeyLayer = CreateString("kCGWindowLayer");
    private static readonly IntPtr KeyAlpha = CreateString("kCGWindowAlpha");
    private static readonly IntPtr KeyBounds = CreateString("kCGWindowBounds");
    private static readonly IntPtr KeyX = CreateString("X");
    private static readonly IntPtr KeyY = CreateString("Y");
    private static readonly IntPtr KeyWidth = CreateString("Width");
    private static readonly IntPtr KeyHeight = CreateString("Height");

    private static IntPtr CreateString(string value)
    {
        var ptr = StringCreateWithCString(IntPtr.Zero, value, KCFStringEncodingUTF8);
        if (ptr == IntPtr.Zero) throw new InvalidOperationException($"CFStringCreateWithCString failed for '{value}'");
        return ptr;
    }

    [LibraryImport("__Internal", EntryPoint = "CGMainDisplayID")]
    private static partial uint MainDisplayIDNative();

    [LibraryImport("__Internal", EntryPoint = "CGDisplayPixelsWide")]
    private static partial nuint DisplayPixelsWideNative(uint display);

    [LibraryImport("__Internal", EntryPoint = "CGDisplayPixelsHigh")]
    private static partial nuint DisplayPixelsHighNative(uint display);

    internal static uint MainDisplayID() => MainDisplayIDNative();
    internal static nuint DisplayPixelsWide(uint display) => DisplayPixelsWideNative(display);
    internal static nuint DisplayPixelsHigh(uint display) => DisplayPixelsHighNative(display);

    /// <summary>
    /// Copies on-screen window info into managed <see cref="WindowInfo"/> records.
    /// Dictionaries inside the CFArray are owned by the array and must not be released;
    /// the array itself is released before returning.
    /// </summary>
    internal static List<WindowInfo> CopyOnScreenWindowInfos()
    {
        var result = new List<WindowInfo>();
        var array = CopyWindowInfo(WindowListOptionOnScreenOnly | WindowListOptionExcludeDesktopElements, 0);
        if (array == IntPtr.Zero) return result;

        try
        {
            var count = ArrayCount(array);
            if (count is < 0 or > 4096) return result;

            for (var i = 0; i < count; i++)
            {
                var dict = ArrayValueAtIndex(array, i);
                if (dict == IntPtr.Zero) continue;

                var pid = ReadInt32(DictGetValue(dict, KeyOwnerPid));
                var layer = ReadInt32(DictGetValue(dict, KeyLayer));
                var alpha = ReadFloat64(DictGetValue(dict, KeyAlpha), 1.0);

                var x = 0; var y = 0; var width = 0; var height = 0;
                var bounds = DictGetValue(dict, KeyBounds);
                if (bounds != IntPtr.Zero)
                {
                    x = ReadInt32(DictGetValue(bounds, KeyX));
                    y = ReadInt32(DictGetValue(bounds, KeyY));
                    width = ReadInt32(DictGetValue(bounds, KeyWidth));
                    height = ReadInt32(DictGetValue(bounds, KeyHeight));
                }

                result.Add(new WindowInfo(pid, x, y, width, height, layer, alpha));
            }
        }
        finally
        {
            Release(array);
        }

        return result;
    }

    private static int ReadInt32(IntPtr number)
        => number != IntPtr.Zero && NumberGetValue32(number, KCFNumberSInt32Type, out var value) ? value : 0;

    private static double ReadFloat64(IntPtr number, double fallback)
        => number != IntPtr.Zero && NumberGetValue64(number, KCFNumberFloat64Type, out var value) ? value : fallback;
}
