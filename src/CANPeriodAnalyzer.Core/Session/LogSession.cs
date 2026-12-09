using CANPeriodAnalyzer.Core.Analysis;
using CANPeriodAnalyzer.Core.Columnar;

namespace CANPeriodAnalyzer.Core.Session;

/// <summary>
/// 一次分析的完整会话：列式索引 + 分析结果 + 生命周期。
/// Dispose 顺序由这里统一负责，避免调用方误用已释放的索引。
/// </summary>
public sealed class LogSession : IDisposable
{
    private bool _disposed;

    public LogSession(CanLogIndex index, PeriodAnalysis analysis, IReadOnlyList<PeriodRule> rules)
    {
        Index = index;
        Analysis = analysis;
        Rules = rules;
    }

    public CanLogIndex Index { get; }

    public PeriodAnalysis Analysis { get; }

    public IReadOnlyList<PeriodRule> Rules { get; }

    public IReadOnlyList<FileRange> FileRanges => Index.FileRanges;

    public int TotalFrames => Index.Count;

    public int TotalViolations => Analysis.TotalViolations;

    /// <summary>
    /// 释放索引。调用方必须先清空 UI 的 ItemsSource，
    /// 否则残留行对象再访问列会读到已清空的块。
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Index.Dispose();
    }
}
