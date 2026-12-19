using TrayCharge.Core.Devices;
using Xunit;

namespace TrayCharge.Tests;

public class LinuxContextProbeTests
{
    // Real-world xprop -root _NET_ACTIVE_WINDOW output formats.
    [Fact]
    public void TryParseActiveWindowId_ExtractsWindowId()
    {
        Assert.True(LinuxContextProbe.TryParseActiveWindowId(
            "_NET_ACTIVE_WINDOW(WINDOW): window id # 0x3a00007", out var id));
        Assert.Equal("0x3a00007", id);
    }

    [Fact]
    public void TryParseActiveWindowId_HandlesTrailingWhitespaceAndCrlf()
    {
        Assert.True(LinuxContextProbe.TryParseActiveWindowId(
            "_NET_ACTIVE_WINDOW(WINDOW): window id # 0x123456 \r\n", out var id));
        Assert.Equal("0x123456", id);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("   ")]
    [InlineData("_NET_ACTIVE_WINDOW: property not found")]
    [InlineData("_NET_ACTIVE_WINDOW(WINDOW): window id # 0x0")]
    [InlineData("_NET_ACTIVE_WINDOW(WINDOW): window id # 0")]
    [InlineData("_NET_ACTIVE_WINDOW(WINDOW): window id #")]
    public void TryParseActiveWindowId_RejectsMissingOrEmpty(string? output)
    {
        Assert.False(LinuxContextProbe.TryParseActiveWindowId(output, out var id));
        Assert.Equal(string.Empty, id);
    }

    [Fact]
    public void HasFullscreenState_DetectsFlagAmongOthers()
    {
        const string output = "_NET_WM_STATE(ATOM) = _NET_WM_STATE_ABOVE,\n\t\t\t_NET_WM_STATE_FULLSCREEN";
        Assert.True(LinuxContextProbe.HasFullscreenState(output));
    }

    [Fact]
    public void HasFullscreenState_FalseWithoutFlag()
    {
        const string output = "_NET_WM_STATE(ATOM) = _NET_WM_STATE_STICKY,\n\t\t\t_NET_WM_STATE_MAXIMIZED_HORZ";
        Assert.False(LinuxContextProbe.HasFullscreenState(output));
    }

    [Fact]
    public void HasFullscreenState_FalseForMissingOrEmpty()
    {
        Assert.False(LinuxContextProbe.HasFullscreenState(null));
        Assert.False(LinuxContextProbe.HasFullscreenState(""));
        Assert.False(LinuxContextProbe.HasFullscreenState("_NET_WM_STATE(ATOM) = _NET_WM_STATE_HIDDEN"));
    }

    [Fact]
    public void HasMaximizedState_RequiresBothAxes()
    {
        const string bothAxes = "_NET_WM_STATE(ATOM) = _NET_WM_STATE_MAXIMIZED_HORZ,\n\t\t\t_NET_WM_STATE_MAXIMIZED_VERT";
        Assert.True(LinuxContextProbe.HasMaximizedState(bothAxes));

        // A single axis is a tiled window (i3, KDE tiling), not maximized.
        const string horizontalOnly = "_NET_WM_STATE(ATOM) = _NET_WM_STATE_MAXIMIZED_HORZ";
        Assert.False(LinuxContextProbe.HasMaximizedState(horizontalOnly));

        const string verticalOnly = "_NET_WM_STATE(ATOM) = _NET_WM_STATE_MAXIMIZED_VERT";
        Assert.False(LinuxContextProbe.HasMaximizedState(verticalOnly));
    }

    [Fact]
    public void HasMaximizedState_IgnoresFullscreenOnlyWindow()
    {
        const string fullscreenOnly = "_NET_WM_STATE(ATOM) = _NET_WM_STATE_FULLSCREEN";
        Assert.False(LinuxContextProbe.HasMaximizedState(fullscreenOnly));
    }
}
