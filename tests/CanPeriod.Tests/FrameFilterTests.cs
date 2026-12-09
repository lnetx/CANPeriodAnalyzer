using CANPeriodAnalyzer.Core.Columnar;
using CANPeriodAnalyzer.Core.Parsing;
using CANPeriodAnalyzer.Core.Query;

namespace CANPeriodAnalyzer.Tests;

public sealed class FrameFilterTests
{
    /// <summary>构造 3 通道 × 2 ID × 2 文件的样本索引。</summary>
    private static CanLogIndex BuildSample(out string[] filePaths)
    {
        var paths = new List<string>();
        var fixtures = new List<AscFixture>();

        for (int file = 0; file < 2; file++)
        {
            var lines = new List<string>();
            for (int i = 0; i < 20; i++)
            {
                uint id = i % 2 == 0 ? 0x100u : 0x200u;
                byte channel = (byte)(1 + file);
                lines.Add($"{i * 0.01:F6} {channel} {id:X} Rx d 2 {file:X2} {i:X2}");
            }

            var fixture = new AscFixture([.. lines]);
            fixtures.Add(fixture);
            paths.Add(fixture.FilePath);
        }

        var builder = new LogIndexBuilder(PayloadMode.Inline);
        foreach (string path in paths)
        {
            builder.AddFile(path, null, CancellationToken.None);
        }

        CanLogIndex index = builder.Build();
        foreach (AscFixture fixture in fixtures)
        {
            fixture.Dispose();
        }

        filePaths = [.. paths];
        return index;
    }

    [Fact]
    public void EmptyFilter_ReturnsAllRows()
    {
        CanLogIndex index = BuildSample(out _);
        try
        {
            Assert.True(FrameFilter.Empty.IsEmpty);
            Assert.Null(FrameFilter.Empty.Execute(index));
        }
        finally
        {
            index.Dispose();
        }
    }

    [Fact]
    public void FilterById_ReturnsOnlyMatchingRows()
    {
        CanLogIndex index = BuildSample(out _);
        try
        {
            var filter = new FrameFilter { Ids = [0x100u] };
            int[]? rows = filter.Execute(index);

            Assert.NotNull(rows);
            Assert.Equal(20, rows!.Length);
            Assert.All(rows, row => Assert.Equal(0x100u, index.Ids[row]));
        }
        finally
        {
            index.Dispose();
        }
    }

    [Fact]
    public void FilterByMultipleIds_MatchesUnion()
    {
        CanLogIndex index = BuildSample(out _);
        try
        {
            var filter = new FrameFilter { Ids = [0x100u, 0x1FFu] };
            int[]? rows = filter.Execute(index);

            Assert.NotNull(rows);
            Assert.Equal(20, rows!.Length);
        }
        finally
        {
            index.Dispose();
        }
    }

    [Fact]
    public void FilterBySourceFile_MatchesOnlyThatFile()
    {
        CanLogIndex index = BuildSample(out _);
        try
        {
            var filter = new FrameFilter { SourceFile = 1 };
            int[]? rows = filter.Execute(index);

            Assert.NotNull(rows);
            Assert.Equal(20, rows!.Length);
            Assert.All(rows, row => Assert.Equal(1, index.SourceFiles[row]));
        }
        finally
        {
            index.Dispose();
        }
    }

    [Fact]
    public void FilterBySourceFileAndChannel_CombinesConditions()
    {
        CanLogIndex index = BuildSample(out _);
        try
        {
            var filter = new FrameFilter { SourceFile = 0, Channel = 1 };
            int[]? rows = filter.Execute(index);

            Assert.NotNull(rows);
            Assert.Equal(20, rows!.Length);
            Assert.All(rows, row =>
            {
                Assert.Equal(0, index.SourceFiles[row]);
                Assert.Equal(1, index.Channels[row]);
            });
        }
        finally
        {
            index.Dispose();
        }
    }

    [Fact]
    public void ConflictingConditions_YieldEmpty()
    {
        CanLogIndex index = BuildSample(out _);
        try
        {
            // 文件 0 只有通道 1
            var filter = new FrameFilter { SourceFile = 0, Channel = 2 };
            int[]? rows = filter.Execute(index);

            Assert.NotNull(rows);
            Assert.Empty(rows!);
        }
        finally
        {
            index.Dispose();
        }
    }

    [Fact]
    public void FilterByTimeRange_RespectsBounds()
    {
        CanLogIndex index = BuildSample(out _);
        try
        {
            var filter = new FrameFilter { FromUs = 50_000, ToUs = 100_000 };
            int[]? rows = filter.Execute(index);

            Assert.NotNull(rows);
            Assert.All(rows!, row =>
            {
                Assert.InRange(index.TimestampsUs[row], 50_000, 100_000);
            });
        }
        finally
        {
            index.Dispose();
        }
    }

    [Fact]
    public void FilterByPayload_FindsMatchingFrame()
    {
        CanLogIndex index = BuildSample(out _);
        try
        {
            // 文件 1、序号 0x05 的那一行 payload 为 "01 05"
            var filter = new FrameFilter { PayloadContains = [0x01, 0x05] };
            int[]? rows = filter.Execute(index);

            Assert.NotNull(rows);
            Assert.Single(rows!);
            Assert.Equal("01 05", index.FormatPayload(rows![0]));
        }
        finally
        {
            index.Dispose();
        }
    }

    [Fact]
    public void ExecuteMask_SetsBitsForMatches()
    {
        CanLogIndex index = BuildSample(out _);
        try
        {
            var filter = new FrameFilter { Ids = [0x200u] };
            var mask = filter.ExecuteMask(index);

            Assert.Equal(index.Count, mask.Length);
            int setBits = 0;
            for (int i = 0; i < mask.Length; i++)
            {
                if (mask[i])
                {
                    setBits++;
                    Assert.Equal(0x200u, index.Ids[i]);
                }
            }

            Assert.Equal(20, setBits);
        }
        finally
        {
            index.Dispose();
        }
    }

    [Fact]
    public void MatchesNaiveLinqSelection()
    {
        CanLogIndex index = BuildSample(out _);
        try
        {
            var filter = new FrameFilter { Ids = [0x100u], Channel = 2 };
            int[]? rows = filter.Execute(index);

            var expected = new List<int>();
            for (int row = 0; row < index.Count; row++)
            {
                if (index.Ids[row] == 0x100 && index.Channels[row] == 2)
                {
                    expected.Add(row);
                }
            }

            Assert.Equal(expected, rows);
        }
        finally
        {
            index.Dispose();
        }
    }
}
