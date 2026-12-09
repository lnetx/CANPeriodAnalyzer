using System.Globalization;
using System.Text;
using CANPeriodAnalyzer.Core.Analysis;
using CANPeriodAnalyzer.Core.Columnar;

namespace CANPeriodAnalyzer.Core.Export;

/// <summary>
/// CSV 报告导出。列与旧版一致（汇总 + 违规明细），并补齐逗号/引号转义。
/// </summary>
public static class CsvReport
{
    public static async Task ExportAsync(
        string savePath,
        CanLogIndex index,
        IReadOnlyList<PeriodSummary> summaries,
        ViolationStore violations,
        IReadOnlyList<PeriodRule> rules)
    {
        // UTF-8 带 BOM：Excel 打开中文不乱码
        await using var writer = new StreamWriter(savePath, false, new UTF8Encoding(true));

        await writer.WriteLineAsync("=== CAN/CAN-FD 报文周期检查汇总报告 ===");
        await writer.WriteLineAsync("通道,CAN ID,期望周期(ms),允许容差(±ms),总帧数,最小周期(ms),最大周期(ms),平均周期(ms),超差总数,判定结果");

        foreach (PeriodSummary summary in summaries)
        {
            string status = summary.IsPass ? "PASS" : "FAIL";
            await writer.WriteLineAsync(string.Join(
                ',',
                Quote($"Ch{summary.Channel}"),
                Quote(summary.CanIdHex),
                summary.ExpectedPeriodMs.ToString(CultureInfo.InvariantCulture),
                summary.ToleranceMs.ToString(CultureInfo.InvariantCulture),
                summary.TotalFrames.ToString(CultureInfo.InvariantCulture),
                summary.MinPeriodMs.ToString(CultureInfo.InvariantCulture),
                summary.MaxPeriodMs.ToString(CultureInfo.InvariantCulture),
                summary.AvgPeriodMs.ToString(CultureInfo.InvariantCulture),
                summary.ViolationCount.ToString(CultureInfo.InvariantCulture),
                Quote(status)));
        }

        await writer.WriteLineAsync();

        await writer.WriteLineAsync("=== 违规/超差报文详细清单 ===");
        await writer.WriteLineAsync("序号,通道,报文ID,绝对时间戳(s),实际周期(ms),期望周期(ms),偏差量(ms),异常类型,来源文件");

        int rowNumber = 1;
        int violationCount = violations.Count;
        for (int i = 0; i < violationCount; i++)
        {
            ViolationEntry entry = violations[i];
            int slot = entry.RuleSlot < rules.Count ? entry.RuleSlot : 0;
            PeriodRule rule = rules.Count > 0 ? rules[slot] : default;

            double actualMs = Math.Round(entry.PeriodUs / 1000.0, 4);
            double diffMs = actualMs - rule.ExpectedPeriodMs;
            string type = entry.PeriodUs / 1000.0 > rule.ExpectedPeriodMs ? "周期过长" : "周期过短";

            await writer.WriteLineAsync(string.Join(
                ',',
                (rowNumber++).ToString(CultureInfo.InvariantCulture),
                Quote($"Ch{entry.Channel}"),
                Quote(FrameFormat.FormatIdHex(rule.CanId)),
                FrameFormat.FormatTimestamp(index.TimestampsUs[entry.Row]),
                actualMs.ToString("F4", CultureInfo.InvariantCulture),
                rule.ExpectedPeriodMs.ToString("F2", CultureInfo.InvariantCulture),
                diffMs.ToString("+0.0000;-0.0000;0.0000", CultureInfo.InvariantCulture),
                Quote(type),
                Quote(index.SourceFileName(entry.Row))));
        }

        await writer.FlushAsync();
    }

    /// <summary>CSV 字段转义：含逗号、引号或换行时用双引号包裹，并把内部引号加倍。</summary>
    private static string Quote(string value)
    {
        if (value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
        {
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        return value;
    }
}
