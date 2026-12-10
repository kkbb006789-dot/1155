using Fx3uMonitor.Communication;

namespace Fx3uMonitor.Tests;

public class Fx3uSerialClientTests
{
    [Fact]
    public void BuildReadCommand_Y0ToY17_MatchesSpecBytes()
    {
        byte[] actual = Fx3uSerialClient.BuildReadCommand(Fx3uSerialClient.AddressY0ToY17, 2);
        byte[] expected = [0x02, 0x30, 0x30, 0x30, 0x41, 0x30, 0x30, 0x32, 0x03, 0x36, 0x36];

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void BuildReadCommand_X0ToX17_MatchesSpecBytes()
    {
        byte[] actual = Fx3uSerialClient.BuildReadCommand(Fx3uSerialClient.AddressX0ToX17, 2);
        byte[] expected = [0x02, 0x30, 0x30, 0x30, 0x38, 0x30, 0x30, 0x32, 0x03, 0x35, 0x44];

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(0, true, "02 37 30 30 30 35 03 46 46")]
    [InlineData(0, false, "02 38 30 30 30 35 03 30 30")]
    [InlineData(1, true, "02 37 30 31 30 35 03 30 30")]
    [InlineData(1, false, "02 38 30 31 30 35 03 30 31")]
    [InlineData(2, true, "02 37 30 32 30 35 03 30 31")]
    [InlineData(2, false, "02 38 30 32 30 35 03 30 32")]
    [InlineData(3, true, "02 37 30 33 30 35 03 30 32")]
    [InlineData(3, false, "02 38 30 33 30 35 03 30 33")]
    [InlineData(4, true, "02 37 30 34 30 35 03 30 33")]
    [InlineData(4, false, "02 38 30 34 30 35 03 30 34")]
    [InlineData(5, true, "02 37 30 35 30 35 03 30 34")]
    [InlineData(5, false, "02 38 30 35 30 35 03 30 35")]
    [InlineData(6, true, "02 37 30 36 30 35 03 30 35")]
    [InlineData(6, false, "02 38 30 36 30 35 03 30 36")]
    [InlineData(7, true, "02 37 30 37 30 35 03 30 36")]
    [InlineData(7, false, "02 38 30 37 30 35 03 30 37")]
    [InlineData(8, true, "02 37 30 38 30 35 03 30 37")]
    [InlineData(8, false, "02 38 30 38 30 35 03 30 38")]
    [InlineData(9, true, "02 37 30 39 30 35 03 30 38")]
    [InlineData(9, false, "02 38 30 39 30 35 03 30 39")]
    [InlineData(10, true, "02 37 30 41 30 35 03 31 30")]
    [InlineData(10, false, "02 38 30 41 30 35 03 31 31")]
    [InlineData(11, true, "02 37 30 42 30 35 03 31 31")]
    [InlineData(11, false, "02 38 30 42 30 35 03 31 32")]
    [InlineData(12, true, "02 37 30 43 30 35 03 31 32")]
    [InlineData(12, false, "02 38 30 43 30 35 03 31 33")]
    [InlineData(13, true, "02 37 30 44 30 35 03 31 33")]
    [InlineData(13, false, "02 38 30 44 30 35 03 31 34")]
    [InlineData(14, true, "02 37 30 45 30 35 03 31 34")]
    [InlineData(14, false, "02 38 30 45 30 35 03 31 35")]
    [InlineData(15, true, "02 37 30 46 30 35 03 31 35")]
    [InlineData(15, false, "02 38 30 46 30 35 03 31 36")]
    public void BuildForceYCommand_AllPoints_MatchesSpecBytes(int yIndex, bool turnOn, string expectedHex)
    {
        byte[] actual = Fx3uSerialClient.BuildForceYCommand(yIndex, turnOn);

        Assert.Equal(expectedHex, Fx3uSerialClient.FormatHex(actual));
    }

    [Fact]
    public void ParseDeviceReadResponse_ValidFrame_DecodesCorrectBits()
    {
        // "5584" -> 0x35+0x35+0x38+0x34+0x03 = 0xD9 ('D', '9')
        byte[] frame = [0x02, 0x35, 0x35, 0x38, 0x34, 0x03, 0x44, 0x39];

        bool[] states = Fx3uSerialClient.ParseDeviceReadResponse(frame);

        Assert.Equal(16, states.Length);
        // Y0~Y3 = '5' (0101) -> Y0, Y2 ON
        Assert.True(states[0]);
        Assert.False(states[1]);
        Assert.True(states[2]);
        Assert.False(states[3]);
        // Y4~Y7 = '5' (0101) -> Y4, Y6 ON
        Assert.True(states[4]);
        Assert.False(states[5]);
        Assert.True(states[6]);
        Assert.False(states[7]);
        // Y10~Y13 = '4' (0100) -> Y12 ON (index 10)
        Assert.False(states[8]);
        Assert.False(states[9]);
        Assert.True(states[10]);
        Assert.False(states[11]);
        // Y14~Y17 = '8' (1000) -> Y17 ON (index 15)
        Assert.False(states[12]);
        Assert.False(states[13]);
        Assert.False(states[14]);
        Assert.True(states[15]);
    }

    [Fact]
    public void ParseDeviceReadResponse_SpecExample0235353834034333_DecodesCorrectBits()
    {
        // 規格書範例封包: 02 35 35 38 34 03 43 33 (範例 Checksum C3 與實際計算 D9 不同，於非嚴格模式驗證資料位元)
        byte[] specFrame = [0x02, 0x35, 0x35, 0x38, 0x34, 0x03, 0x43, 0x33];

        bool[] states = Fx3uSerialClient.ParseDeviceReadResponse(specFrame, validateChecksum: false);

        Assert.Equal(16, states.Length);
        Assert.True(states[0]);   // Y0 / X0
        Assert.True(states[2]);   // Y2 / X2
        Assert.True(states[4]);   // Y4 / X4
        Assert.True(states[6]);   // Y6 / X6
        Assert.True(states[10]);  // Y12 / X12
        Assert.True(states[15]);  // Y17 / X17
        Assert.Equal(6, states.Count(s => s));
    }

    [Fact]
    public void ParseDeviceReadResponse_InvalidChecksum_ThrowsInvalidDataException()
    {
        byte[] badChecksumFrame = [0x02, 0x35, 0x35, 0x38, 0x34, 0x03, 0x43, 0x33];

        Assert.Throws<InvalidDataException>(() => Fx3uSerialClient.ParseDeviceReadResponse(badChecksumFrame));
    }

    [Fact]
    public void MockFx3uClient_ConnectForceAndRead_WorksAsExpected()
    {
        using IFx3uClient client = new MockFx3uClient();
        Assert.False(client.IsConnected);

        client.Connect("MOCK");
        Assert.True(client.IsConnected);
        Assert.Equal("MOCK", client.PortName);

        Assert.True(client.ForceY(0, true));
        Assert.True(client.ForceY(10, true));
        bool[] yStates = client.ReadY0ToY17();
        Assert.True(yStates[0]);
        Assert.True(yStates[10]);
        Assert.False(yStates[1]);

        Assert.True(client.ForceY(0, false));
        Assert.False(client.ReadY0ToY17()[0]);

        ((MockFx3uClient)client).SetX(5, true);
        Assert.True(client.ReadX0ToX17()[5]);

        client.Disconnect();
        Assert.False(client.IsConnected);
    }

    [Theory]
    [InlineData("Y", 0, "Y0")]
    [InlineData("Y", 7, "Y7")]
    [InlineData("Y", 8, "Y10")]
    [InlineData("Y", 15, "Y17")]
    [InlineData("X", 8, "X10")]
    [InlineData("X", 15, "X17")]
    public void GetPointLabel_ReturnsOctalNaming(string prefix, int index, string expected)
    {
        Assert.Equal(expected, Fx3uSerialClient.GetPointLabel(prefix, index));
    }
}
