using CANPeriodAnalyzer.Core.Columnar;

namespace CANPeriodAnalyzer.Core.Analysis;

/// <summary>一次周期分析的全部产物：汇总行 + 越界明细。</summary>
public sealed class PeriodAnalysis
{
    public PeriodAnalysis(IReadOnlyList<PeriodSummary> summaries, ViolationStore violations)
    {
        Summaries = summaries;
        Violations = violations;
    }

    public IReadOnlyList<PeriodSummary> Summaries { get; }

    public ViolationStore Violations { get; }

    public int TotalViolations => Violations.Count;
}

/// <summary>
/// 一次列扫描完成周期分析：
/// 状态全部用扁平数组（下标 = channel * ruleCount + slot），
/// 按 FileRanges 分段重置 lastTs，因此绝不跨文件误算周期。
/// </summary>
public static class PeriodScanner
{
    private const int MaxChannel = 256;

    public static PeriodAnalysis Scan(
        CanLogIndex index,
        IReadOnlyList<PeriodRule> rules,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(rules);

        if (rules.Count == 0 || index.Count == 0)
        {
            return new PeriodAnalysis([], new ViolationStore(0));
        }

        int ruleCount = rules.Count;
        int stateCount = MaxChannel * ruleCount;

        var lastTs = new long[stateCount];
        var hasLast = new bool[stateCount];
        var frameCount = new long[stateCount];
        var periodCount = new long[stateCount];
        var sumUs = new long[stateCount];
        var minUs = new long[stateCount];
        var maxUs = new long[stateCount];
        var violationCount = new int[stateCount];

        for (int i = 0; i < stateCount; i++)
        {
            minUs[i] = long.MaxValue;
            maxUs[i] = long.MinValue;
        }

        var rulesByCanId = BuildRuleLookup(rules);
        var violations = new ViolationStore(Math.Max(index.Count / 64, 64));
        var usedChannels = new bool[MaxChannel];

        int processed = 0;
        int progressStep = Math.Max(index.Count / 100, 1);

        foreach (FileRange range in index.FileRanges)
        {
            // 每个文件独立计算周期：段首清空「上一帧时间戳」
            Array.Clear(hasLast);
            Array.Clear(lastTs);

            int end = Math.Min(range.EndRow, index.Count);
            for (int row = range.StartRow; row < end; row++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (++processed % progressStep == 0)
                {
                    progress?.Report((double)processed / index.Count);
                }

                byte channel = index.Channels[row];
                if (!rulesByCanId.TryGetValue(index.Ids[row], out RuleSlotList? slots))
                {
                    continue;
                }

                usedChannels[channel] = true;
                long timestampUs = index.TimestampsUs[row];

                for (int s = 0; s < slots.Count; s++)
                {
                    int slot = slots[s];
                    int state = channel * ruleCount + slot;

                    if (!hasLast[state])
                    {
                        hasLast[state] = true;
                        lastTs[state] = timestampUs;
                        frameCount[state]++;
                        continue;
                    }

                    long periodUs = timestampUs - lastTs[state];
                    lastTs[state] = timestampUs;
                    frameCount[state]++;

                    // 乱序/脏时间戳：丢弃负周期
                    if (periodUs < 0)
                    {
                        continue;
                    }

                    periodCount[state]++;
                    sumUs[state] += periodUs;
                    if (periodUs < minUs[state])
                    {
                        minUs[state] = periodUs;
                    }

                    if (periodUs > maxUs[state])
                    {
                        maxUs[state] = periodUs;
                    }

                    double periodMs = periodUs / 1000.0;
                    double diff = Math.Abs(periodMs - rules[slot].ExpectedPeriodMs);
                    if (diff > rules[slot].ToleranceMs)
                    {
                        violationCount[state]++;

                        violations.Add(new ViolationEntry
                        {
                            Row = row,
                            PeriodUs = periodUs,
                            RuleSlot = (ushort)slot,
                            Channel = channel,
                            SourceFile = index.SourceFiles[row],
                        });
                    }
                }
            }
        }

        progress?.Report(1d);

        var summaries = BuildSummaries(index, rules, frameCount, periodCount, sumUs, minUs, maxUs, usedChannels, violationCount);

        return new PeriodAnalysis(summaries, violations);
    }

    private static List<PeriodSummary> BuildSummaries(
        CanLogIndex index,
        IReadOnlyList<PeriodRule> rules,
        long[] frameCount,
        long[] periodCount,
        long[] sumUs,
        long[] minUs,
        long[] maxUs,
        bool[] usedChannels,
        int[] violationCount)
    {
        int ruleCount = rules.Count;
        var summaries = new List<PeriodSummary>();

        for (int channel = 0; channel < MaxChannel; channel++)
        {
            if (!usedChannels[channel])
            {
                continue;
            }

            for (int slot = 0; slot < ruleCount; slot++)
            {
                int state = channel * ruleCount + slot;
                long periods = periodCount[state];
                PeriodRule rule = rules[slot];

                double min = periods > 0 ? Math.Round(minUs[state] / 1000.0, 3) : 0;
                double max = periods > 0 ? Math.Round(maxUs[state] / 1000.0, 3) : 0;
                double avg = periods > 0 ? Math.Round(sumUs[state] / (double)periods / 1000.0, 3) : 0;

                summaries.Add(new PeriodSummary(
                    slot,
                    rule.CanId,
                    FrameFormat.FormatIdHex(rule.CanId),
                    (byte)channel,
                    rule.ExpectedPeriodMs,
                    rule.ToleranceMs,
                    frameCount[state],
                    min,
                    max,
                    avg,
                    violationCount[state]));
            }
        }

        _ = index;
        return summaries;
    }

    /// <summary>CanId → 规则槽位列表（保持规则原始顺序，便于定位到具体规则行）。</summary>
    private static Dictionary<uint, RuleSlotList> BuildRuleLookup(IReadOnlyList<PeriodRule> rules)
    {
        var lookup = new Dictionary<uint, RuleSlotList>(rules.Count);
        for (int slot = 0; slot < rules.Count; slot++)
        {
            uint canId = rules[slot].CanId;
            if (!lookup.TryGetValue(canId, out RuleSlotList? list))
            {
                list = new RuleSlotList();
                lookup[canId] = list;
            }

            list.Add(slot);
        }

        return lookup;
    }

    /// <summary>避免每个 CanId 一个 List&lt;int&gt; 的额外开销。</summary>
    private sealed class RuleSlotList
    {
        private int _slot0 = -1;
        private List<int>? _extra;

        public int Count => _slot0 < 0 ? 0 : _extra is null ? 1 : _extra.Count + 1;

        public int this[int index] => index == 0 ? _slot0 : _extra![index - 1];

        public void Add(int slot)
        {
            if (_slot0 < 0)
            {
                _slot0 = slot;
                return;
            }

            _extra ??= [];
            _extra.Add(slot);
        }
    }
}
