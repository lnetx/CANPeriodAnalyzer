using CANPeriodAnalyzer.Core.Analysis;
using CANPeriodAnalyzer.Core.Columnar;
using CANPeriodAnalyzer.Core.Export;
using CANPeriodAnalyzer.Core.Parsing;

namespace CANPeriodAnalyzer.Tests;

public sealed class CsvReportTests
{
    [Fact]
    public async Task Export_WritesSummaryAndViolationSections()
    {
        var dir = Path.Combine(Path.GetTempPath(), "canperiod-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);

        var fixture = new AscFixture(
            "0.000000 1 100 Rx d 1 00",
            "0.010000 1 100 Rx d 1 00",
            "0.050000 1 100 Rx d 1 00");

        try
        {
            var builder = new LogIndexBuilder(PayloadMode.Inline);
            builder.AddFile(fixture.FilePath, null, CancellationToken.None);
            CanLogIndex index = builder.Build();

            try
            {
                var rules = new[] { new PeriodRule(0x100, 10, 1) };
                PeriodAnalysis analysis = PeriodScanner.Scan(index, rules);

                string csvPath = Path.Combine(dir, "report.csv");
                await CsvReport.ExportAsync(csvPath, index, analysis.Summaries, analysis.Violations, rules);

                string content = await File.ReadAllTextAsync(csvPath);

                Assert.Contains("报文周期检查汇总报告", content);
                Assert.Contains("违规/超差报文详细清单", content);
                Assert.Contains("0x100", content);
                Assert.Contains("周期过长", content);

                // 带 BOM 的 UTF-8
                byte[] bytes = await File.ReadAllBytesAsync(csvPath);
                Assert.Equal(0xEF, bytes[0]);
                Assert.Equal(0xBB, bytes[1]);
                Assert.Equal(0xBF, bytes[2]);
            }
            finally
            {
                index.Dispose();
            }
        }
        finally
        {
            fixture.Dispose();
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch
            {
                // 清理失败不影响断言
            }
        }
    }

    [Fact]
    public async Task Export_EscapesFileNameWithComma()
    {
        var dir = Path.Combine(Path.GetTempPath(), "canperiod-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);

        // 文件名里带逗号，验证 CSV 转义（Windows 文件名不允许引号）
        string filePath = Path.Combine(dir, "log,a.asc");
        File.WriteAllText(filePath, "0.000000 1 100 Rx d 1 00\r\n0.020000 1 100 Rx d 1 00\r\n");

        try
        {
            var builder = new LogIndexBuilder(PayloadMode.Inline);
            builder.AddFile(filePath, null, CancellationToken.None);
            CanLogIndex index = builder.Build();

            try
            {
                var rules = new[] { new PeriodRule(0x100, 10, 1) };
                PeriodAnalysis analysis = PeriodScanner.Scan(index, rules);

                string csvPath = Path.Combine(dir, "report.csv");
                await CsvReport.ExportAsync(csvPath, index, analysis.Summaries, analysis.Violations, rules);

                string content = await File.ReadAllTextAsync(csvPath);

                // 含逗号的字段整体用双引号包裹
                Assert.Contains("\"log,a.asc\"", content);
            }
            finally
            {
                index.Dispose();
            }
        }
        finally
        {
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch
            {
                // 清理失败不影响断言
            }
        }
    }
}
