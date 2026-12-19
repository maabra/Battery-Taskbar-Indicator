using TrayCharge.Core.Devices;
using Xunit;

namespace TrayCharge.Tests;

/// <summary>
/// Unit tests for the pure macOS window-state classifier. The native CGWindowList
/// interop in <see cref="MacContextProbe"/> needs macOS hardware; these cover the
/// decision logic that turns a window list into fullscreen/maximized/unknown states.
/// </summary>
public class MacContextProbeTests
{
    private const int Pid = 4242;

    private static WindowInfo Win(int pid, int w, int h, int layer = 0, double alpha = 1.0) =>
        new(pid, 0, 0, w, h, layer, alpha);

    [Fact]
    public void FullscreenWindow_ExactlyCoversDisplay()
    {
        var (fs, max) = MacContextProbe.ClassifyWindowState(
            [Win(Pid, 1920, 1080)], Pid, 1920, 1080);
        Assert.True(fs);
        Assert.False(max);
    }

    [Fact]
    public void WindowLargerThanDisplay_StillCountsAsFullscreen()
    {
        // Some apps report bounds slightly beyond the display (e.g. scaling quirks).
        var (fs, _) = MacContextProbe.ClassifyWindowState(
            [Win(Pid, 1921, 1081)], Pid, 1920, 1080);
        Assert.True(fs);
    }

    [Fact]
    public void ZoomedWindow_LeavesMenuBarStrip_AndCountsAsMaximized()
    {
        // macOS zoom leaves the ~25pt menu bar visible: 1920x1055 on a 1080p display.
        var (fs, max) = MacContextProbe.ClassifyWindowState(
            [Win(Pid, 1920, 1055)], Pid, 1920, 1080);
        Assert.False(fs);
        Assert.True(max);
    }

    [Fact]
    public void SmallWindow_IsNeitherFullscreenNorMaximized()
    {
        var (fs, max) = MacContextProbe.ClassifyWindowState(
            [Win(Pid, 800, 600)], Pid, 1920, 1080);
        Assert.False(fs);
        Assert.False(max);
    }

    [Fact]
    public void WindowsFromOtherApps_AreIgnored()
    {
        var (fs, max) = MacContextProbe.ClassifyWindowState(
            [Win(Pid + 1, 1920, 1080)], Pid, 1920, 1080);
        Assert.Null(fs);
        Assert.Null(max);
    }

    [Fact]
    public void MissingOwnerInfo_YieldsUnknown()
    {
        // macOS withholds kCGWindowOwnerPID without Screen Recording permission.
        var (fs, max) = MacContextProbe.ClassifyWindowState(
            [Win(0, 1920, 1080)], Pid, 1920, 1080);
        Assert.Null(fs);
        Assert.Null(max);
    }

    [Fact]
    public void NonNormalLayerWindows_AreIgnored()
    {
        // A fullscreen-looking overlay from another layer (e.g. panel) must not count.
        var (fs, _) = MacContextProbe.ClassifyWindowState(
            [Win(Pid, 1920, 1080, layer: 21)], Pid, 1920, 1080);
        Assert.Null(fs);
    }

    [Fact]
    public void InvisibleWindows_AreIgnored()
    {
        var (fs, _) = MacContextProbe.ClassifyWindowState(
            [Win(Pid, 1920, 1080, alpha: 0.0)], Pid, 1920, 1080);
        Assert.Null(fs);
    }

    [Fact]
    public void LargestCandidateWindow_DecidesState()
    {
        // A zoomed main window plus a small helper panel: the largest decides.
        var (fs, max) = MacContextProbe.ClassifyWindowState(
            [Win(Pid, 400, 300), Win(Pid, 1920, 1055)], Pid, 1920, 1080);
        Assert.False(fs);
        Assert.True(max);
    }

    [Fact]
    public void EmptyWindowList_YieldsUnknown()
    {
        var (fs, max) = MacContextProbe.ClassifyWindowState([], Pid, 1920, 1080);
        Assert.Null(fs);
        Assert.Null(max);
    }

    [Theory]
    [InlineData(0, 1080)]
    [InlineData(1920, 0)]
    [InlineData(-1, -1)]
    public void InvalidScreenSize_YieldsUnknown(int w, int h)
    {
        var (fs, max) = MacContextProbe.ClassifyWindowState([Win(Pid, w, h)], Pid, w, h);
        Assert.Null(fs);
        Assert.Null(max);
    }

    [Fact]
    public void ZeroDegenerateWindows_AreIgnored()
    {
        var (fs, _) = MacContextProbe.ClassifyWindowState(
            [Win(Pid, 0, 0), Win(Pid, 1920, 0)], Pid, 1920, 1080);
        Assert.Null(fs);
    }

    [Fact]
    public void TinyDisplay_ZoomStillDetected()
    {
        // 800x600 with a 25pt menu bar: 575/600 = 95.8% coverage.
        var (fs, max) = MacContextProbe.ClassifyWindowState(
            [Win(Pid, 800, 575)], Pid, 800, 600);
        Assert.False(fs);
        Assert.True(max);
    }

    [Fact]
    public void JustBelowZoomThreshold_IsNotMaximized()
    {
        // 85% coverage is a large normal window, not zoomed.
        var (fs, max) = MacContextProbe.ClassifyWindowState(
            [Win(Pid, 1632, 918)], Pid, 1920, 1080); // 0.7225 coverage
        Assert.False(fs);
        Assert.False(max);
    }
}
