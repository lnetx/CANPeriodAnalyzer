using CANPeriodAnalyzer.ViewModels;

namespace CANPeriodAnalyzer.Tests;

public sealed class CheckRuleTests
{
    [Theory]
    [InlineData("0x123", 0x123u)]
    [InlineData("123", 0x123u)]
    [InlineData("0X18FF50E5", 0x18FF50E5u)]
    [InlineData("18FF50E5x", 0x18FF50E5u)]
    [InlineData("  7bb  ", 0x7BBu)]
    [InlineData("0x0", 0u)]
    public void TryGetCanId_ParsesCommonFormats(string text, uint expected)
    {
        var rule = new CheckRule { CanIdHex = text };

        Assert.True(rule.TryGetCanId(out uint id));
        Assert.Equal(expected, id);
        Assert.True(rule.IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("0x")]
    [InlineData("0x12G")]
    [InlineData("ZZZ")]
    [InlineData("123456789")]
    public void TryGetCanId_RejectsInvalidInput(string text)
    {
        var rule = new CheckRule { CanIdHex = text };

        Assert.False(rule.TryGetCanId(out _));
        Assert.False(rule.IsValid);
    }

    [Fact]
    public void InvalidId_DoesNotThrow()
    {
        var rule = new CheckRule { CanIdHex = "0x12G" };

        // 旧实现会在属性 getter 里抛 FormatException
        Assert.False(rule.IsValid);
        PeriodRuleConversion_IsSafe(rule);
    }

    private static void PeriodRuleConversion_IsSafe(CheckRule rule)
    {
        // ToPeriodRule 对非法 ID 也返回 0，而不是抛异常
        var periodRule = rule.ToPeriodRule();
        Assert.Equal(0u, periodRule.CanId);
    }

    [Fact]
    public void NegativePeriodOrTolerance_IsInvalid()
    {
        var rule = new CheckRule { CanIdHex = "0x100", ExpectedPeriodMs = -1 };
        Assert.False(rule.IsValid);

        rule.ExpectedPeriodMs = 10;
        rule.ToleranceMs = -1;
        Assert.False(rule.IsValid);

        rule.ToleranceMs = 0;
        Assert.True(rule.IsValid);
    }

    [Fact]
    public void CanIdHexNormalized_ReflectsParsedValue()
    {
        var rule = new CheckRule { CanIdHex = "18ff50e5x" };
        Assert.Equal("0x18FF50E5", rule.CanIdHexNormalized);

        rule.CanIdHex = "not-a-number";
        Assert.Equal("not-a-number", rule.CanIdHexNormalized);
    }
}
