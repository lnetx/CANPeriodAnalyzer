using CANPeriodAnalyzer.Core.Columnar;

namespace CANPeriodAnalyzer.Tests;

public sealed class AscParserTests
{
    [Fact]
    public void ClassicAsc_ParsesAllFields()
    {
        using var fixture = new AscFixture(
            "0.100000 1 123 Rx d 8 01 02 03 04 05 06 07 08",
            "0.120000 2 18FF50E5x Tx d 4 AA BB CC DD");

        CanLogIndex index = fixture.Build();

        Assert.Equal(2, index.Count);

        Assert.Equal(100_000, index.TimestampsUs[0]);
        Assert.Equal(0x123u, index.Ids[0]);
        Assert.Equal(1, index.Channels[0]);
        Assert.Equal(8, index.Lengths[0]);
        Assert.False(index.IsTx(0));
        Assert.False(index.IsExtended(0));
        Assert.Equal("01 02 03 04 05 06 07 08", index.FormatPayload(0));

        Assert.Equal(120_000, index.TimestampsUs[1]);
        Assert.Equal(0x18FF50E5u, index.Ids[1]);
        Assert.Equal(2, index.Channels[1]);
        Assert.True(index.IsTx(1));
        Assert.True(index.IsExtended(1));
        Assert.Equal("AA BB CC DD", index.FormatPayload(1));
    }

    [Fact]
    public void CrlfAndNoTrailingNewline_AreHandled()
    {
        using var fixture = new AscFixture(
            "0.1 1 100 Rx d 2 11 22",
            "0.2 1 100 Rx d 2 33 44");

        CanLogIndex index = fixture.Build();
        Assert.Equal(2, index.Count);
    }

    [Fact]
    public void EmptyFile_YieldsZeroFrames()
    {
        using var fixture = new AscFixture();
        CanLogIndex index = fixture.Build();

        Assert.Equal(0, index.Count);
        Assert.Equal(0, index.BytesPerFrame);
    }

    [Fact]
    public void NegativeTimestamp_IsPreserved()
    {
        using var fixture = new AscFixture("-0.500000 1 100 Rx d 3 01 02 03");
        CanLogIndex index = fixture.Build(PayloadMode.Inline);

        Assert.Equal(-500_000, index.TimestampsUs[0]);
    }

    [Fact]
    public void NonFrameLines_AreSkipped()
    {
        using var fixture = new AscFixture(
            "// comment line",
            "0.1 1 100 Rx d 2 11 22",
            "Statistic: D 0 H 0",
            "Begin Triggerblock",
            "0.2 1 100 Rx d 2 33 44");

        CanLogIndex index = fixture.Build();

        Assert.Equal(2, index.Count);
    }

    [Fact]
    public void VectorCanFd_ParsesFullPayload()
    {
        string data = string.Join(' ', Enumerable.Range(0, 16).Select(i => i.ToString("X2")));
        using var fixture = new AscFixture($"0.003837 CANFD 2 Rx 617 0 0 a 16 {data} 0.5 12.3");

        CanLogIndex index = fixture.Build();

        Assert.Equal(1, index.Count);
        Assert.Equal(0x617u, index.Ids[0]);
        Assert.Equal(2, index.Channels[0]);
        Assert.Equal(16, index.Lengths[0]);
        Assert.True(index.IsFd(0));
        Assert.Equal(data, index.FormatPayload(0));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(8, 8)]
    [InlineData(9, 12)]
    [InlineData(10, 16)]
    [InlineData(11, 20)]
    [InlineData(12, 24)]
    [InlineData(13, 32)]
    [InlineData(14, 48)]
    [InlineData(15, 64)]
    public void CanFdDlcCode_MapsToByteLength(int dlcCode, int expectedLength)
    {
        string data = string.Join(' ', Enumerable.Repeat("00", expectedLength));
        // CANFD 行至少需要 10 个 token，长度为 0 时补一个信号解码列
        string line = expectedLength == 0
            ? $"0.1 CANFD 1 Rx 100 0 0 {dlcCode:X} 0 0.0"
            : $"0.1 CANFD 1 Rx 100 0 0 {dlcCode:X} {expectedLength} {data}";

        using var fixture = new AscFixture(line);
        CanLogIndex index = fixture.Build();

        Assert.Equal(1, index.Count);
        Assert.Equal(expectedLength, index.Lengths[0]);
    }

    [Fact]
    public void ZhouLigong_ReceiveSendWords_AreParsed()
    {
        using var fixture = new AscFixture(
            "0.100000 1 101 接收 d 8 01 02 03 04 05 06 07 08",
            "0.200000 2 102 发送 d 2 AA BB");

        CanLogIndex index = fixture.Build();

        Assert.Equal(2, index.Count);
        Assert.Equal(0x101u, index.Ids[0]);
        Assert.Equal(1, index.Channels[0]);
        Assert.False(index.IsTx(0));
        Assert.Equal("01 02 03 04 05 06 07 08", index.FormatPayload(0));

        Assert.Equal(0x102u, index.Ids[1]);
        Assert.Equal(2, index.Channels[1]);
        Assert.True(index.IsTx(1));
        Assert.Equal("AA BB", index.FormatPayload(1));
    }

    [Fact]
    public void RelativeTimestamps_AreAccumulated()
    {
        using var fixture = new AscFixture(
            ["0.100000 1 100 Rx d 1 01", "0.050000 1 100 Rx d 1 02", "0.050000 1 100 Rx d 1 03"],
            "date Mon Jan 01 00:00:00 2024\ntimestamps relative");

        CanLogIndex index = fixture.Build();

        Assert.Equal(100_000, index.TimestampsUs[0]);
        Assert.Equal(150_000, index.TimestampsUs[1]);
        Assert.Equal(200_000, index.TimestampsUs[2]);
    }

    [Fact]
    public void InlineAndLazy_ProduceSamePayload()
    {
        string data = string.Join(' ', Enumerable.Range(0, 16).Select(i => (i * 7 % 256).ToString("X2")));
        using var fixture = new AscFixture($"0.003837 CANFD 2 Rx 617 0 0 a 16 {data}");

        CanLogIndex inline = fixture.Build(PayloadMode.Inline);
        CanLogIndex lazy = fixture.Build(PayloadMode.LazyFile);

        Assert.Equal(inline.Count, lazy.Count);
        Assert.Equal(inline.FormatPayload(0), lazy.FormatPayload(0));
        Assert.Equal(data, lazy.FormatPayload(0));

        inline.Dispose();
        lazy.Dispose();
    }

    [Fact]
    public void Inline_IndexBytes_MatchesClassicBudget()
    {
        using var fixture = new AscFixture("0.100000 1 100 Rx d 8 01 02 03 04 05 06 07 08");
        CanLogIndex index = fixture.Build(PayloadMode.Inline);

        // 16 B 基础列 + 8 B payload qword
        Assert.Equal(24, index.BytesPerFrame);
    }

    [Fact]
    public void Header_IsCaptured()
    {
        using var fixture = new AscFixture(
            ["0.1 1 100 Rx d 1 01"],
            "date Mon Jan 01 00:00:00 2024\nbase hex 0x0 0");

        CanLogIndex index = fixture.Build();

        Assert.Contains(index.HeaderLines, line => line.Contains("base", StringComparison.OrdinalIgnoreCase));
    }
}
