namespace CANPeriodAnalyzer.Core.Analysis;

/// <summary>
/// 一条 (通道, 规则) 的周期汇总。不可变：
/// 整表在分析结束时一次性产出，之后只会被整体灌入 ObservableList，不再逐属性变化。
/// </summary>
public sealed record PeriodSummary(
    int RuleSlot,
    uint CanId,
    string CanIdHex,
    byte Channel,
    double ExpectedPeriodMs,
    double ToleranceMs,
    long TotalFrames,
    double MinPeriodMs,
    double MaxPeriodMs,
    double AvgPeriodMs,
    int ViolationCount)
{
    /// <summary>该 (通道, ID) 是否全程无超差。</summary>
    public bool IsPass => ViolationCount == 0;

    /// <summary>是否真的采到了周期（帧数 ≥ 2 才有周期）。</summary>
    public bool HasPeriodData => TotalFrames > 1;
}
