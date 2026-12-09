namespace CANPeriodAnalyzer.Core.Analysis;

/// <summary>一条周期检查规则（对应界面「监控规则配置」一行）。</summary>
public readonly record struct PeriodRule(uint CanId, double ExpectedPeriodMs, double ToleranceMs)
{
    public bool IsValid => ToleranceMs >= 0 && ExpectedPeriodMs >= 0;
}
