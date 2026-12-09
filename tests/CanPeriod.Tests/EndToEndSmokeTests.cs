using CANPeriodAnalyzer.Core.Analysis;
using CANPeriodAnalyzer.Core.Columnar;
using CANPeriodAnalyzer.Core.Export;
using CANPeriodAnalyzer.Core.Parsing;
using CANPeriodAnalyzer.Core.Query;
using CANPeriodAnalyzer.Core.Session;

namespace CANPeriodAnalyzer.Tests;

/// <summary>端到端冒烟：构建 → 分析 → 过滤 → 违规溯源 → 导出，模拟界面调用链。</summary>
public sealed class EndToEndSmokeTests
{
    [Fact]
    public async Task FullPipeline_FromFilesToCsv()
    {
        var directory = Path.Combine(Path.GetTempPath(), "canperiod-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        try
        {
            // 文件 A：0x100 周期 10ms（合格），0x200 周期 30ms（超差）
            string fileA = Path.Combine(directory, "a.asc");
            await File.WriteAllTextAsync(fileA, BuildAsc(specs:
            [
                (0x100, 1, 0.000),
                (0x100, 1, 0.010),
                (0x100, 1, 0.020),
                (0x200, 1, 0.000),
                (0x200, 1, 0.030),
            ]));

            // 文件 B：同 ID 不同通道，验证通道隔离
            string fileB = Path.Combine(directory, "b.asc");
            await File.WriteAllTextAsync(fileB, BuildAsc(specs:
            [
                (0x100, 2, 1.000),
                (0x100, 2, 1.010),
            ]));

            var builder = new LogIndexBuilder(PayloadMode.Inline);
            builder.AddFile(fileA, null, CancellationToken.None);
            builder.AddFile(fileB, null, CancellationToken.None);
            CanLogIndex index = builder.Build();

            using var session = new LogSession(
                index,
                PeriodScanner.Scan(index, [new PeriodRule(0x100, 10, 1), new PeriodRule(0x200, 10, 1)]),
                [new PeriodRule(0x100, 10, 1), new PeriodRule(0x200, 10, 1)]);

            // 1. 汇总行：(通道, ID) 维度共 4 行（通道 1/2 × 规则 2 条）
            Assert.Equal(4, session.Analysis.Summaries.Count);
            Assert.Equal(7, session.TotalFrames);

            // 2. 文件 A 的 0x200 超差 1 次，文件 B 的 0x100 无超差
            Assert.Equal(1, session.TotalViolations);

            // 3. 过滤：文件 B 的全部帧
            int[]? fileBRows = new FrameFilter { SourceFile = 1 }.Execute(index);
            Assert.Equal(2, fileBRows!.Length);
            Assert.All(fileBRows, row => Assert.Equal("b.asc", index.SourceFileName(row)));

            // 4. 违规溯源：二分定位回原始行号
            ViolationEntry violation = session.Analysis.Violations[0];
            var view = new FrameVirtualList(index);
            int viewIndex = view.IndexOfRow(violation.Row);
            Assert.Equal(violation.Row, viewIndex);
            Assert.Equal(0x200u, view[viewIndex].CanId);
            Assert.Equal("0.030000", view[viewIndex].Time);

            // 5. 导出 CSV 并可读回
            string csv = Path.Combine(directory, "report.csv");
            await CsvReport.ExportAsync(csv, index, session.Analysis.Summaries, session.Analysis.Violations, session.Rules);

            string content = await File.ReadAllTextAsync(csv);
            Assert.Contains("0x200", content);
            Assert.Contains("周期过长", content);

            // 违规只发生在文件 A
            Assert.Contains("a.asc", content);
            Assert.DoesNotContain("b.asc", content);
        }
        finally
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch
            {
                // 清理失败不影响断言
            }
        }
    }

    private static string BuildAsc((uint Id, byte Channel, double Time)[] specs)
    {
        var lines = specs.Select(s => $"{s.Time:F6} {s.Channel} {s.Id:X} Rx d 2 AA BB");
        return string.Join("\r\n", lines) + "\r\n";
    }
}
