using System.Collections;
using System.Globalization;
using CANPeriodAnalyzer.Core.Columnar;

namespace CANPeriodAnalyzer.Core.Analysis;

/// <summary>
/// 违规清单的轻量行对象：只在可见时创建，字段按需从 ViolationStore / CanLogIndex 读取。
/// </summary>
public sealed class ViolationRow
{
    private readonly CanLogIndex _index;
    private readonly PeriodRule _rule;
    private readonly ViolationEntry _entry;
    private readonly ViolationVirtualList? _owner;
    private readonly int _viewIndex;

    private string? _sourceFile;
    private string? _channel;
    private string? _frameIndex;
    private string? _time;
    private string? _actual;
    private string? _expected;
    private string? _diff;
    private string? _type;

    internal ViolationRow(
        CanLogIndex index,
        PeriodRule rule,
        in ViolationEntry entry,
        ViolationVirtualList? owner,
        int viewIndex)
    {
        _index = index;
        _rule = rule;
        _entry = entry;
        _owner = owner;
        _viewIndex = viewIndex;
    }

    public int RowNumber => _entry.Row;

    internal int ViewIndex => _viewIndex;

    internal bool BelongsTo(ViolationVirtualList list) => ReferenceEquals(_owner, list);

    public byte ChannelValue => _entry.Channel;

    public ushort RuleSlot => _entry.RuleSlot;

    public uint CanId => _rule.CanId;

    public string CanIdHex => FrameFormat.FormatIdHex(_rule.CanId);

    public string SourceFileName => _sourceFile ??= _index.SourceFileName(_entry.Row);

    /// <summary>帧全局序号（1 基），与原始帧表「序号」列一致。</summary>
    public string FrameIndex => _frameIndex ??= (_entry.Row + 1).ToString(CultureInfo.InvariantCulture);

    public string Channel => _channel ??= _entry.Channel.ToString(CultureInfo.InvariantCulture);

    public string Time => _time ??= FrameFormat.FormatTimestamp(_index.TimestampsUs[_entry.Row]);

    /// <summary>实测周期（ms，4 位小数），与旧版口径一致。</summary>
    public string ActualPeriodMs => _actual ??= Math.Round(_entry.PeriodUs / 1000.0, 4).ToString("F4", CultureInfo.InvariantCulture);

    public string ExpectedPeriodMs => _expected ??= _rule.ExpectedPeriodMs.ToString("F2", CultureInfo.InvariantCulture);

    public string DiffMs => _diff ??= (Math.Round(_entry.PeriodUs / 1000.0, 4) - _rule.ExpectedPeriodMs)
        .ToString("+0.0000;-0.0000;0.0000", CultureInfo.InvariantCulture);

    public string ViolationType => _type ??= _entry.PeriodUs / 1000.0 > _rule.ExpectedPeriodMs ? "周期过长" : "周期过短";

    public override string ToString() => $"{SourceFileName} {Channel} #{FrameIndex} {Time} {ActualPeriodMs}ms {DiffMs}";
}

/// <summary>
/// 违规清单的虚拟 <see cref="IList"/>：百万级违规也只物化可见行。
/// rows 可为按文件筛选后的视图下标数组。
/// </summary>
public sealed class ViolationVirtualList : IList, IList<ViolationRow>
{
    private readonly CanLogIndex _index;
    private readonly IReadOnlyList<PeriodRule> _rules;
    private readonly ViolationStore _store;
    private readonly int[]? _filtered;

    public ViolationVirtualList(
        CanLogIndex index,
        IReadOnlyList<PeriodRule> rules,
        ViolationStore store,
        int[]? filteredEntries = null)
    {
        _index = index;
        _rules = rules;
        _store = store;
        _filtered = filteredEntries;
    }

    public int Count => _filtered?.Length ?? _store.Count;

    public ViolationRow this[int index]
    {
        get
        {
            int entryIndex = Map(index);
            ViolationEntry entry = _store[entryIndex];
            int slot = entry.RuleSlot < _rules.Count ? entry.RuleSlot : 0;
            PeriodRule rule = _rules.Count > 0 ? _rules[slot] : default;
            return new ViolationRow(_index, rule, entry, this, index);
        }
    }

    public int IndexOf(ViolationRow item) =>
        item is not null && item.BelongsTo(this) ? item.ViewIndex : -1;

    public bool Contains(ViolationRow item) => IndexOf(item) >= 0;

    private int Map(int viewIndex)
    {
        if ((uint)viewIndex >= (uint)Count)
        {
            throw new ArgumentOutOfRangeException(nameof(viewIndex));
        }

        return _filtered is null ? viewIndex : _filtered[viewIndex];
    }

    public void CopyTo(ViolationRow[] array, int arrayIndex)
    {
        for (int i = 0; i < Count; i++)
        {
            array[arrayIndex + i] = this[i];
        }
    }

    public IEnumerator<ViolationRow> GetEnumerator()
    {
        for (int i = 0; i < Count; i++)
        {
            yield return this[i];
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    object? IList.this[int index]
    {
        get => this[index];
        set => throw new NotSupportedException("虚拟列表是只读视图");
    }

    bool IList.IsFixedSize => true;

    bool IList.IsReadOnly => true;

    bool ICollection.IsSynchronized => false;

    object ICollection.SyncRoot => this;

    int IList.Add(object? value) => throw new NotSupportedException("虚拟列表是只读视图");

    void IList.Clear() => throw new NotSupportedException("虚拟列表是只读视图");

    void IList.Insert(int index, object? value) => throw new NotSupportedException("虚拟列表是只读视图");

    void IList.Remove(object? value) => throw new NotSupportedException("虚拟列表是只读视图");

    void IList.RemoveAt(int index) => throw new NotSupportedException("虚拟列表是只读视图");

    bool IList.Contains(object? value) => value is ViolationRow row && Contains(row);

    int IList.IndexOf(object? value) => value is ViolationRow row ? IndexOf(row) : -1;

    void ICollection.CopyTo(Array array, int index)
    {
        for (int i = 0; i < Count; i++)
        {
            array.SetValue(this[i], index + i);
        }
    }

    bool ICollection<ViolationRow>.IsReadOnly => true;

    ViolationRow IList<ViolationRow>.this[int index]
    {
        get => this[index];
        set => throw new NotSupportedException("虚拟列表是只读视图");
    }

    void IList<ViolationRow>.Insert(int index, ViolationRow item) => throw new NotSupportedException("虚拟列表是只读视图");

    void IList<ViolationRow>.RemoveAt(int index) => throw new NotSupportedException("虚拟列表是只读视图");

    void ICollection<ViolationRow>.Add(ViolationRow item) => throw new NotSupportedException("虚拟列表是只读视图");

    void ICollection<ViolationRow>.Clear() => throw new NotSupportedException("虚拟列表是只读视图");

    bool ICollection<ViolationRow>.Remove(ViolationRow item) => throw new NotSupportedException("虚拟列表是只读视图");
}
