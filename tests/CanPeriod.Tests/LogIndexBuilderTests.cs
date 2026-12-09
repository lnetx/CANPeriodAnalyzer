using CANPeriodAnalyzer.Core.Columnar;
using CANPeriodAnalyzer.Core.Parsing;

namespace CANPeriodAnalyzer.Tests;

public sealed class LogIndexBuilderTests
{
    [Fact]
    public void MultipleFiles_ProduceFileRangesAndSourceColumn()
    {
        var fixture1 = new AscFixture(
            "0.000000 1 100 Rx d 1 00",
            "0.010000 1 100 Rx d 1 00");
        var fixture2 = new AscFixture(
            "1.000000 2 200 Rx d 1 00",
            "1.010000 2 200 Rx d 1 00",
            "1.020000 2 200 Rx d 1 00");

        try
        {
            var builder = new LogIndexBuilder(PayloadMode.Inline);
            builder.AddFile(fixture1.FilePath, null, CancellationToken.None);
            builder.AddFile(fixture2.FilePath, null, CancellationToken.None);
            CanLogIndex index = builder.Build();

            try
            {
                Assert.Equal(5, index.Count);
                Assert.Equal(2, index.FileRanges.Count);

                Assert.Equal(0, index.FileRanges[0].StartRow);
                Assert.Equal(2, index.FileRanges[0].FrameCount);
                Assert.Equal(2, index.FileRanges[1].StartRow);
                Assert.Equal(3, index.FileRanges[1].FrameCount);

                Assert.Equal(0, index.SourceFiles[0]);
                Assert.Equal(0, index.SourceFiles[1]);
                Assert.Equal(1, index.SourceFiles[2]);
                Assert.Equal(1, index.SourceFiles[4]);

                Assert.Equal(Path.GetFileName(fixture1.FilePath), index.SourceFileName(0));
                Assert.Equal(Path.GetFileName(fixture2.FilePath), index.SourceFileName(2));
            }
            finally
            {
                index.Dispose();
            }
        }
        finally
        {
            fixture1.Dispose();
            fixture2.Dispose();
        }
    }

    [Fact]
    public void ResolveMode_FallsBackToInlineWhenAnyFileIsBlf()
    {
        PayloadMode mode = LogIndexBuilder.ResolveMode(
            ["C:\\logs\\a.asc", "C:\\logs\\b.blf"],
            PayloadMode.LazyFile);

        Assert.Equal(PayloadMode.Inline, mode);
    }

    [Fact]
    public void ResolveMode_KeepsLazyForAscOnly()
    {
        PayloadMode mode = LogIndexBuilder.ResolveMode(
            ["C:\\logs\\a.asc", "C:\\logs\\b.asc"],
            PayloadMode.LazyFile);

        Assert.Equal(PayloadMode.LazyFile, mode);
    }

    [Fact]
    public void ResolveMode_KeepsInlineAsRequested()
    {
        PayloadMode mode = LogIndexBuilder.ResolveMode(["C:\\logs\\a.asc"], PayloadMode.Inline);
        Assert.Equal(PayloadMode.Inline, mode);
    }

    [Fact]
    public void LazyMode_RecordsLineOffsetsAndReadsPayload()
    {
        using var fixture = new AscFixture(
            "0.000000 1 100 Rx d 4 11 22 33 44",
            "0.010000 1 100 Rx d 4 55 66 77 88");

        var builder = new LogIndexBuilder(PayloadMode.LazyFile);
        builder.AddFile(fixture.FilePath, null, CancellationToken.None);
        CanLogIndex index = builder.Build();

        try
        {
            Assert.Equal(PayloadMode.LazyFile, index.Mode);
            Assert.Equal("11 22 33 44", index.FormatPayload(0));
            Assert.Equal("55 66 77 88", index.FormatPayload(1));
        }
        finally
        {
            index.Dispose();
        }
    }

    [Fact]
    public void MixedClassicAndFd_PayloadLayoutStaysAligned()
    {
        // 经典帧在前、FD 长帧在后：验证偏移表补齐逻辑
        string fdData = string.Join(' ', Enumerable.Range(0, 16).Select(i => (i + 1).ToString("X2")));

        using var fixture = new AscFixture(
            "0.000000 1 100 Rx d 8 01 02 03 04 05 06 07 08",
            "0.010000 1 100 Rx d 2 AA BB",
            $"0.020000 CANFD 1 Rx 100 0 0 a 16 {fdData}",
            "0.030000 1 100 Rx d 4 CC DD EE FF",
            "0.040000 1 100 Rx d 8 11 12 13 14 15 16 17 18");

        var builder = new LogIndexBuilder(PayloadMode.Inline);
        builder.AddFile(fixture.FilePath, null, CancellationToken.None);
        CanLogIndex index = builder.Build();

        try
        {
            Assert.Equal(5, index.Count);
            Assert.Equal("01 02 03 04 05 06 07 08", index.FormatPayload(0));
            Assert.Equal("AA BB", index.FormatPayload(1));
            Assert.Equal(fdData, index.FormatPayload(2));
            Assert.Equal("CC DD EE FF", index.FormatPayload(3));
            Assert.Equal("11 12 13 14 15 16 17 18", index.FormatPayload(4));
        }
        finally
        {
            index.Dispose();
        }
    }
}
