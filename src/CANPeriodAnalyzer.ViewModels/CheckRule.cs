using System.Globalization;
using CANPeriodAnalyzer.Core.Analysis;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CANPeriodAnalyzer.ViewModels;

/// <summary>
/// 界面上一行周期检查规则。CanId 解析不再在属性 getter 里抛异常，
/// 而是通过 TryParse 暴露 IsValid，非法输入只影响该行判定。
/// </summary>
public partial class CheckRule : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsValid))]
    [NotifyPropertyChangedFor(nameof(CanIdHexNormalized))]
    private string _canIdHex = "0x123";

    [ObservableProperty]
    private double _expectedPeriodMs = 20.0;

    [ObservableProperty]
    private double _toleranceMs = 2.0;

    [ObservableProperty]
    private bool _isEnabled = true;

    /// <summary>规范化后的十六进制文本（用于持久化与显示）。</summary>
    public string CanIdHexNormalized => TryGetCanId(out uint id) ? FrameFormatHex(id) : CanIdHex;

    /// <summary>该行是否可用于分析：ID 可解析、周期/容差非负。</summary>
    public bool IsValid =>
        TryGetCanId(out _)
        && ExpectedPeriodMs >= 0
        && ToleranceMs >= 0;

    /// <summary>解析 CAN ID：支持 "0x101"、"101"、"0x18FF50E5"、"18FF50E5x"。</summary>
    public bool TryGetCanId(out uint canId)
    {
        canId = 0;
        string text = (CanIdHex ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            return false;
        }

        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            text = text[2..];
        }

        text = text.TrimEnd('x', 'X');
        if (text.Length == 0 || text.Length > 8)
        {
            return false;
        }

        return uint.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out canId);
    }

    public PeriodRule ToPeriodRule()
    {
        TryGetCanId(out uint canId);
        return new PeriodRule(canId, ExpectedPeriodMs, ToleranceMs);
    }

    private static string FrameFormatHex(uint id) => "0x" + id.ToString("X3", CultureInfo.InvariantCulture);
}
