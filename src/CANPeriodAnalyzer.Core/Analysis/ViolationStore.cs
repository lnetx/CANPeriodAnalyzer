namespace CANPeriodAnalyzer.Core.Analysis;

/// <summary>一条越界记录。结构体数组存储，规模可接近帧数也不产生每项对象。</summary>
public struct ViolationEntry
{
    /// <summary>原始行号（0 基），可直接用于 IndexOfRow 溯源。</summary>
    public int Row;

    /// <summary>实测周期（微秒），显示时才换算成毫秒。</summary>
    public long PeriodUs;

    /// <summary>命中的规则槽位。</summary>
    public ushort RuleSlot;

    public byte Channel;

    public byte SourceFile;
}

/// <summary>增长式结构数组，一次分配、只追加，构建完成后只读。</summary>
public sealed class ViolationStore
{
    private ViolationEntry[] _entries;

    internal ViolationStore(int capacity)
    {
        _entries = new ViolationEntry[Math.Max(capacity, 64)];
    }

    public int Count { get; private set; }

    public ReadOnlySpan<ViolationEntry> Entries => _entries.AsSpan(0, Count);

    public ViolationEntry this[int index] => _entries[index];

    internal void Add(in ViolationEntry entry)
    {
        if (Count == _entries.Length)
        {
            Array.Resize(ref _entries, _entries.Length * 2);
        }

        _entries[Count++] = entry;
    }

    /// <summary>按规则槽位统计超差数，供汇总表「超差数」列使用。</summary>
    public int[] CountByRuleSlot(int slotCount)
    {
        var counts = new int[Math.Max(slotCount, 1)];
        ReadOnlySpan<ViolationEntry> entries = Entries;
        for (int i = 0; i < entries.Length; i++)
        {
            ushort slot = entries[i].RuleSlot;
            if (slot < counts.Length)
            {
                counts[slot]++;
            }
        }

        return counts;
    }
}
