using TrayCharge.Core.Devices;

namespace TrayCharge.Tests;

public sealed class BlueZTests
{
    [Theory]
    [InlineData("y 73", true, 73)]
    [InlineData("y 0", true, 0)]
    [InlineData("u 73", false, 0)]
    [InlineData("y 101", true, 101)]
    [InlineData("", false, 0)]
    public void ReadByteProperty_ParsesBusctlSignature(string input, bool expected, int expectedValue)
    {
        Assert.Equal(expected, BlueZProvider.TryReadBusctlByte(input, out var value));
        Assert.Equal(expectedValue, value);
    }

    [Theory]
    [InlineData("b true", true, true)]
    [InlineData("b false", true, false)]
    [InlineData("s true", false, false)]
    [InlineData(null, false, false)]
    public void ReadBooleanProperty_RequiresBooleanSignature(string? input, bool expected, bool expectedValue)
    {
        Assert.Equal(expected, BlueZProvider.TryReadBusctlBoolean(input, out var value));
        Assert.Equal(expectedValue, value);
    }

    [Fact]
    public void ReadObjectPath_OnlyAcceptsBlueZObjectPaths()
    {
        Assert.Equal("/org/bluez/hci0/dev_AA_BB", BlueZProvider.TryReadObjectPath("o /org/bluez/hci0/dev_AA_BB"));
        Assert.Null(BlueZProvider.TryReadObjectPath("o /org/example/device"));
        Assert.Null(BlueZProvider.TryReadObjectPath("s /org/bluez/hci0/dev_AA_BB"));
    }

    [Theory]
    [InlineData("s \"Wireless Gamepad\"", "Wireless Gamepad")]
    [InlineData("s \"Headset \\\"Pro\\\"\"", "Headset \"Pro\"")]
    [InlineData("b true", null)]
    public void ReadStringProperty_ParsesQuotedBusctlString(string input, string? expected)
    {
        Assert.Equal(expected, BlueZProvider.TryReadBusctlString(input));
    }
}
