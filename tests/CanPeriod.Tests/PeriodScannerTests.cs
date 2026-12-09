using CANPeriodAnalyzer.Core.Analysis;
using CANPeriodAnalyzer.Core.Columnar;
using CANPeriodAnalyzer.Core.Parsing;

namespace CANPeriodAnalyzer.Tests;

public sealed class PeriodScannerTests
{
    private static CanLogIndex BuildIndex(params string[] lines)
    {
        var fixture = new AscFixture(lines);
        try
        {
            var builder = new LogIndexBuilder(PayloadMode.Inline);
            builder.AddFile(fixture.FilePath, null, CancellationToken.None);
            return builder.Build();
        }
        finally
        {
            fixture.Dispose();
        }
    }

    /// <summary>朴素逐帧实现，作为列式实现的对照基准。</summary>
    private static List<(int Channel, uint CanId, long Frames, double Min, double Max, double Avg, int Violations)> NaiveScan(
        CanLogIndex index,
        IReadOnlyList<PeriodRule> rules)
    {
        var result = new List<(int, uint, long, double, double, double, int)>();

        foreach (FileRange range in index.FileRanges)
        {
            var byKey = new Dictionary<(byte Channel, uint Id), List<long>>();
            for (int row = range.StartRow; row < range.EndRow; row++)
            {
                var key = (index.Channels[row], index.Ids[row]);
                if (!byKey.TryGetValue(key, out List<long>? list))
                {
                    list = [];
                    byKey[key] = list;
                }

                list.Add(index.TimestampsUs[row]);
            }

            foreach (PeriodRule rule in rules)
            {
                foreach (var kvp in byKey)
                {
                    if (kvp.Key.Id != rule.CanId)
                    {
                        continue;
                    }

                    var periods = new List<double>();
                    for (int i = 1; i < kvp.Value.Count; i++)
                    {
                        long delta = kvp.Value[i] - kvp.Value[i - 1];
                        if (delta >= 0)
                        {
                            periods.Add(delta / 1000.0);
                        }
                    }

                    int violations = periods.Count(p => Math.Abs(p - rule.ExpectedPeriodMs) > rule.ToleranceMs);
                    result.Add((
                        kvp.Key.Channel,
                        rule.CanId,
                        kvp.Value.Count,
                        periods.Count > 0 ? Math.Round(periods.Min(), 3) : 0,
                        periods.Count > 0 ? Math.Round(periods.Max(), 3) : 0,
                        periods.Count > 0 ? Math.Round(periods.Average(), 3) : 0,
                        violations));
                }
            }
        }

        return result;
    }

    [Fact]
    public void SteadyPeriod_NoViolations()
    {
        var lines = new List<string>();
        for (int i = 1; i <= 10; i++)
        {
            lines.Add($"{i * 0.010:F6} 1 100 Rx d 8 00 00 00 00 00 00 00 00");
        }

        using CanLogIndexHandle handle = new(BuildIndex([.. lines]));
        var rules = new[] { new PeriodRule(0x100, 10, 1) };

        PeriodAnalysis analysis = PeriodScanner.Scan(handle.Index, rules);

        PeriodSummary summary = Assert.Single(analysis.Summaries);
        Assert.Equal(10, summary.TotalFrames);
        Assert.Equal(0, summary.ViolationCount);
        Assert.True(summary.IsPass);
        Assert.Equal(10.0, summary.MinPeriodMs, 3);
        Assert.Equal(10.0, summary.MaxPeriodMs, 3);
        Assert.Equal(10.0, summary.AvgPeriodMs, 3);
    }

    [Fact]
    public void LongPeriod_IsReportedAsViolation()
    {
        using CanLogIndexHandle handle = new(BuildIndex(
            "0.000000 1 100 Rx d 1 00",
            "0.010000 1 100 Rx d 1 00",
            "0.038000 1 100 Rx d 1 00"));

        var rules = new[] { new PeriodRule(0x100, 10, 1) };
        PeriodAnalysis analysis = PeriodScanner.Scan(handle.Index, rules);

        Assert.Equal(1, analysis.TotalViolations);
        ViolationEntry entry = analysis.Violations[0];
        Assert.Equal(28_000, entry.PeriodUs);
        Assert.Equal(2, entry.Row);

        PeriodSummary summary = Assert.Single(analysis.Summaries);
        Assert.Equal(1, summary.ViolationCount);
        Assert.False(summary.IsPass);
        Assert.Equal(28.0, summary.MaxPeriodMs, 3);
    }

    [Fact]
    public void ChannelsAreIsolated()
    {
        // 同一 ID 在两个通道上，通道 1 周期 10ms，通道 2 周期 20ms
        using CanLogIndexHandle handle = new(BuildIndex(
            "0.000000 1 100 Rx d 1 00",
            "0.000000 2 100 Rx d 1 00",
            "0.010000 1 100 Rx d 1 00",
            "0.020000 2 100 Rx d 1 00"));

        var rules = new[] { new PeriodRule(0x100, 10, 1) };
        PeriodAnalysis analysis = PeriodScanner.Scan(handle.Index, rules);

        PeriodSummary channel1 = analysis.Summaries.Single(s => s.Channel == 1);
        PeriodSummary channel2 = analysis.Summaries.Single(s => s.Channel == 2);

        Assert.Equal(10.0, channel1.AvgPeriodMs, 3);
        Assert.Equal(0, channel1.ViolationCount);

        Assert.Equal(20.0, channel2.AvgPeriodMs, 3);
        Assert.Equal(1, channel2.ViolationCount);
    }

    [Fact]
    public void ZeroPeriod_IsValidNotSentinel()
    {
        // 时间戳完全相同：周期 0ms 合法（回归旧版把 0 当「无数据」的缺陷）
        using CanLogIndexHandle handle = new(BuildIndex(
            "0.010000 1 100 Rx d 1 00",
            "0.010000 1 100 Rx d 1 00",
            "0.010000 1 100 Rx d 1 00"));

        var rules = new[] { new PeriodRule(0x100, 0, 1) };
        PeriodAnalysis analysis = PeriodScanner.Scan(handle.Index, rules);

        PeriodSummary summary = Assert.Single(analysis.Summaries);
        Assert.Equal(0.0, summary.MinPeriodMs, 6);
        Assert.Equal(0.0, summary.MaxPeriodMs, 6);
        Assert.Equal(0.0, summary.AvgPeriodMs, 6);
        Assert.Equal(0, summary.ViolationCount);
        Assert.NotEqual(double.MaxValue, summary.MinPeriodMs);
    }

    [Fact]
    public void MultiFile_DoesNotCrossComputePeriod()
    {
        var fixture1 = new AscFixture(
            "0.000000 1 100 Rx d 1 00",
            "0.010000 1 100 Rx d 1 00");
        var fixture2 = new AscFixture(
            "5.000000 1 100 Rx d 1 00",
            "5.010000 1 100 Rx d 1 00");

        try
        {
            var builder = new LogIndexBuilder(PayloadMode.Inline);
            builder.AddFile(fixture1.FilePath, null, CancellationToken.None);
            builder.AddFile(fixture2.FilePath, null, CancellationToken.None);
            CanLogIndex index = builder.Build();

            try
            {
                var rules = new[] { new PeriodRule(0x100, 10, 1) };
                PeriodAnalysis analysis = PeriodScanner.Scan(index, rules);

                PeriodSummary summary = Assert.Single(analysis.Summaries);

                // 4 帧，各自文件内 1 个周期 → 共 2 个周期，绝不能出现 4990ms 的跨文件周期
                Assert.Equal(4, summary.TotalFrames);
                Assert.Equal(0, summary.ViolationCount);
                Assert.Equal(10.0, summary.MaxPeriodMs, 3);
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
    public void NegativePeriod_IsDiscardedButLastTimestampAdvances()
    {
        using CanLogIndexHandle handle = new(BuildIndex(
            "0.010000 1 100 Rx d 1 00",
            "0.005000 1 100 Rx d 1 00",
            "0.020000 1 100 Rx d 1 00"));

        var rules = new[] { new PeriodRule(0x100, 10, 1) };
        PeriodAnalysis analysis = PeriodScanner.Scan(handle.Index, rules);

        PeriodSummary summary = Assert.Single(analysis.Summaries);
        Assert.Equal(3, summary.TotalFrames);

        // 第一段 10→5ms 为负周期被丢弃；第二段 5→20ms = 15ms 正常参与统计
        Assert.Equal(15.0, summary.MaxPeriodMs, 3);
        Assert.Equal(1, summary.ViolationCount);
    }

    [Fact]
    public void MissingChannelRuleCombination_ProducesZeroFrameRow()
    {
        using CanLogIndexHandle handle = new(BuildIndex(
            "0.000000 1 100 Rx d 1 00",
            "0.010000 1 100 Rx d 1 00",
            "0.000000 2 200 Rx d 1 00",
            "0.010000 2 200 Rx d 1 00"));

        var rules = new[]
        {
            new PeriodRule(0x100, 10, 1),
            new PeriodRule(0x200, 10, 1),
        };

        PeriodAnalysis analysis = PeriodScanner.Scan(handle.Index, rules);

        // 出现过的通道 × 全部规则，均应有一行（缺失组合 TotalFrames = 0）
        Assert.Equal(4, analysis.Summaries.Count);

        PeriodSummary missing = analysis.Summaries.Single(s => s.Channel == 1 && s.CanId == 0x200);
        Assert.Equal(0, missing.TotalFrames);
        Assert.Equal(0.0, missing.MinPeriodMs, 6);
        Assert.Equal(0.0, missing.AvgPeriodMs, 6);
    }

    [Fact]
    public void MatchesNaiveImplementation()
    {
        var random = new Random(20241208);
        var lines = new List<string>();
        uint[] ids = [0x100, 0x200, 0x7BB];
        double timestamp = 0;

        for (int i = 0; i < 400; i++)
        {
            uint id = ids[random.Next(ids.Length)];
            byte channel = (byte)(1 + random.Next(2));
            timestamp += random.Next(5, 25) / 1000.0;
            lines.Add($"{timestamp:F6} {channel} {id:X} Rx d 2 {random.Next(256):X2} {random.Next(256):X2}");
        }

        using CanLogIndexHandle handle = new(BuildIndex([.. lines]));
        var rules = new[]
        {
            new PeriodRule(0x100, 10, 2),
            new PeriodRule(0x200, 15, 3),
            new PeriodRule(0x7BB, 20, 5),
        };

        PeriodAnalysis analysis = PeriodScanner.Scan(handle.Index, rules);
        var naive = NaiveScan(handle.Index, rules);

        Assert.NotEmpty(naive);

        foreach ((int channel, uint canId, long frames, double min, double max, double avg, int violations) in naive)
        {
            PeriodSummary? actual = analysis.Summaries
                .Cast<PeriodSummary?>()
                .FirstOrDefault(s => s!.Channel == channel && s.CanId == canId);

            Assert.NotNull(actual);
            Assert.Equal(frames, actual!.TotalFrames);
            Assert.Equal(min, actual.MinPeriodMs, 3);
            Assert.Equal(max, actual.MaxPeriodMs, 3);
            Assert.Equal(avg, actual.AvgPeriodMs, 3);
            Assert.Equal(violations, actual.ViolationCount);
        }
    }

    [Fact]
    public void EmptyRules_YieldsEmptyAnalysis()
    {
        using CanLogIndexHandle handle = new(BuildIndex("0.000000 1 100 Rx d 1 00"));
        PeriodAnalysis analysis = PeriodScanner.Scan(handle.Index, []);

        Assert.Empty(analysis.Summaries);
        Assert.Equal(0, analysis.TotalViolations);
    }

    /// <summary>测试用索引生命周期包装，保证断言失败也能释放。</summary>
    private sealed class CanLogIndexHandle : IDisposable
    {
        public CanLogIndexHandle(CanLogIndex index) => Index = index;

        public CanLogIndex Index { get; }

        public void Dispose() => Index.Dispose();
    }
}
