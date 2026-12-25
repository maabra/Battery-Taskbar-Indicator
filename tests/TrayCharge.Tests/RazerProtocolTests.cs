using TrayCharge.Core.Devices;

namespace TrayCharge.Tests;

public sealed class RazerProtocolTests
{
    private static readonly RazerVendorProtocol Protocol = new();

    private static byte[] Response(byte tid, byte id, byte status, byte arg1, bool corruptCrc = false)
    {
        var rep = new byte[91];
        rep[0] = 0x00; // report id
        var a = rep.AsSpan(1);
        a[0] = status;
        a[1] = tid;
        a[6] = 0x07;
        a[7] = id;
        a[9] = arg1;
        byte crc = 0;
        for (var i = 2; i < 88; i++) crc ^= a[i];
        a[88] = corruptCrc ? (byte)(crc ^ 0xFF) : crc;
        return rep;
    }

    [Fact]
    public void Queries_Are91ByteReadonlyFeatureReports()
    {
        var queries = Protocol.BuildFeatureQueries(91, "0000");
        Assert.Equal(2, queries.Count);
        foreach (var q in queries)
        {
            Assert.Equal(91, q.Length);
            Assert.Equal(0x00, q[0]);
            Assert.Equal(0x00, q[1]); // status: new command
            Assert.Equal(RazerVendorProtocol.MouseTid, q[2]);
            Assert.Equal(0x02, q[6]); // data size
            Assert.Equal(0x07, q[7]); // command class
        }

        Assert.Equal(RazerVendorProtocol.IdBattery, queries[0][8]);
        Assert.Equal(RazerVendorProtocol.IdCharging, queries[1][8]);

        // The report id precedes the 90-byte report, whose checksum covers bytes 2..87 and sits at 88.
        byte crc = 0;
        for (var i = 2; i < 88; i++) crc ^= queries[0][1 + i];
        Assert.Equal(crc, queries[0][1 + 88]);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(128, 50)]
    [InlineData(255, 100)]
    public void BatteryReply_Maps255ScaleToPercent(byte raw, int expected)
    {
        var reading = Protocol.Parse(0, 0x0001, Response(RazerVendorProtocol.MouseTid, RazerVendorProtocol.IdBattery, 0x02, raw));
        Assert.NotNull(reading);
        Assert.Equal(expected, reading!.Value.Percent);
        Assert.True(reading.Value.PercentKnown);
        Assert.Equal(ConnectionType.HidWireless24Ghz, reading.Value.Connection);
    }

    [Fact]
    public void ChargingReply_CarriesFlagWithoutPercent()
    {
        var on = Protocol.Parse(1, 0x0001, Response(RazerVendorProtocol.MouseTid, RazerVendorProtocol.IdCharging, 0x02, 0x01));
        Assert.NotNull(on);
        Assert.True(on!.Value.Charging);
        Assert.False(on.Value.PercentKnown);

        var off = Protocol.Parse(1, 0x0001, Response(RazerVendorProtocol.MouseTid, RazerVendorProtocol.IdCharging, 0x02, 0x00));
        Assert.NotNull(off);
        Assert.False(off!.Value.Charging);
    }

    [Theory]
    [InlineData(0x01)] // busy receiver
    [InlineData(0x05)] // unsupported / error status
    public void BusyOrErrorStatus_IsRejected(byte status)
    {
        Assert.Null(Protocol.Parse(0, 0x0001, Response(RazerVendorProtocol.MouseTid, RazerVendorProtocol.IdBattery, status, 200)));
    }

    [Fact]
    public void WrongTidBadCrcOrGarbage_IsRejected()
    {
        Assert.Null(Protocol.Parse(0, 0x0001, Response(0x9F, RazerVendorProtocol.IdBattery, 0x02, 200)));
        Assert.Null(Protocol.Parse(0, 0x0001, Response(RazerVendorProtocol.MouseTid, RazerVendorProtocol.IdBattery, 0x02, 200, corruptCrc: true)));
        Assert.Null(Protocol.Parse(0, 0x0001, new byte[91]));
        Assert.Null(Protocol.Parse(0, 0x0001, new byte[10]));
    }

    [Fact]
    public void FeatureMode_IsDeclared()
    {
        Assert.True(Protocol.UsesFeatureReports);
        Assert.Equal("1532", Protocol.VidToken);
        Assert.True(Protocol.MatchesCollection(0x0001, 64, 64));
        Assert.False(Protocol.MatchesCollection(0xFF01, 64, 64));
    }
}
