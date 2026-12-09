using System.Collections;
using CANPeriodAnalyzer.Core.Columnar;

namespace CANPeriodAnalyzer.Core.Query;

/// <summary>
/// 虚拟列表：实现非泛型 <see cref="IList"/> 且索引器 O(1)，WPF 的 ListCollectionView
/// 会直接包一层而不会枚举复制。索引器每次只构造一个轻量行对象。
/// </summary>
public sealed class FrameVirtualList : IList, IList<CanFrameRow>
{
    private readonly CanLogIndex _index;
    private readonly int[]? _rows;
    private readonly BitArray? _highlight;

    /// <param name="index">列式索引。</param>
    /// <param name="rows">过滤后的原始行号视图；null 表示全量。</param>
    /// <param name="highlight">按原始行号索引的高亮位图；null 表示无高亮。</param>
    public FrameVirtualList(CanLogIndex index, int[]? rows = null, BitArray? highlight = null)
    {
        _index = index ?? throw new ArgumentNullException(nameof(index));
        _rows = rows;
        _highlight = highlight;

        if (highlight is not null && highlight.Length != index.Count)
        {
            throw new ArgumentException("高亮位图长度必须与索引行数一致", nameof(highlight));
        }
    }

    public CanLogIndex Index => _index;

    public int Count => _rows?.Length ?? _index.Count;

    public CanFrameRow this[int index]
    {
        get
        {
            int row = Map(index);
            return new CanFrameRow(_index, row, _highlight is not null && _highlight[row], this, index);
        }
    }

    public int GetOriginalRow(int viewIndex) => Map(viewIndex);

    /// <summary>
    /// 把原始行号映射回视图下标；不在视图内返回 -1。
    /// 全量视图 O(1)，过滤视图 O(log n)。
    /// </summary>
    public int IndexOfRow(int originalRow)
    {
        if (_rows is null)
        {
            return (uint)originalRow < (uint)_index.Count ? originalRow : -1;
        }

        int found = Array.BinarySearch(_rows, originalRow);
        return found >= 0 ? found : -1;
    }

    private int Map(int viewIndex)
    {
        if ((uint)viewIndex >= (uint)Count)
        {
            throw new ArgumentOutOfRangeException(nameof(viewIndex), viewIndex, $"索引超出范围 [0, {Count})");
        }

        return _rows is null ? viewIndex : _rows[viewIndex];
    }

    public int IndexOf(CanFrameRow item) =>
        item is not null && item.BelongsTo(this) ? item.ViewIndex : -1;

    public bool Contains(CanFrameRow item) => IndexOf(item) >= 0;

    public void CopyTo(CanFrameRow[] array, int arrayIndex)
    {
        for (int i = 0; i < Count; i++)
        {
            array[arrayIndex + i] = this[i];
        }
    }

    public IEnumerator<CanFrameRow> GetEnumerator()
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

    bool IList.Contains(object? value) => value is CanFrameRow row && Contains(row);

    int IList.IndexOf(object? value) => value is CanFrameRow row ? IndexOf(row) : -1;

    void ICollection.CopyTo(Array array, int index)
    {
        for (int i = 0; i < Count; i++)
        {
            array.SetValue(this[i], index + i);
        }
    }

    bool ICollection<CanFrameRow>.IsReadOnly => true;

    CanFrameRow IList<CanFrameRow>.this[int index]
    {
        get => this[index];
        set => throw new NotSupportedException("虚拟列表是只读视图");
    }

    void IList<CanFrameRow>.Insert(int index, CanFrameRow item) => throw new NotSupportedException("虚拟列表是只读视图");

    void IList<CanFrameRow>.RemoveAt(int index) => throw new NotSupportedException("虚拟列表是只读视图");

    void ICollection<CanFrameRow>.Add(CanFrameRow item) => throw new NotSupportedException("虚拟列表是只读视图");

    void ICollection<CanFrameRow>.Clear() => throw new NotSupportedException("虚拟列表是只读视图");

    bool ICollection<CanFrameRow>.Remove(CanFrameRow item) => throw new NotSupportedException("虚拟列表是只读视图");
}
