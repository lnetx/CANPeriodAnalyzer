using System.Globalization;
using CANPeriodAnalyzer.Core.Query;

namespace CANPeriodAnalyzer.Core.Columnar;

/// <summary>
/// 供 WPF 绑定使用的轻量行对象：只在真正需要显示时创建（虚拟化后屏幕上只有几十个），
/// 字段按需从列式索引读取，字符串在行对象内缓存。没有 INotifyPropertyChanged。
/// </summary>
public sealed class CanFrameRow
{
    private readonly CanLogIndex _index;
    private readonly FrameVirtualList? _owner;
    private readonly int _viewIndex;

    private string? _sourceFile;
    private string? _index1Based;
    private string? _time;
    private string? _channel;
    private string? _id;
    private string? _direction;
    private string? _length;
    private string? _data;

    public CanFrameRow(CanLogIndex index, int row, bool highlighted = false)
        : this(index, row, highlighted, null, -1)
    {
    }

    internal CanFrameRow(CanLogIndex index, int row, bool highlighted, FrameVirtualList? owner, int viewIndex)
    {
        _index = index;
        _owner = owner;
        _viewIndex = viewIndex;
        RowNumber = row;
        IsHighlighted = highlighted;
    }

    /// <summary>在原始索引中的行号（0 基）。</summary>
    public int RowNumber { get; }

    public bool IsHighlighted { get; }

    internal int ViewIndex => _viewIndex;

    internal bool BelongsTo(FrameVirtualList list) => ReferenceEquals(_owner, list);

    /// <summary>帧全局序号（1 基），保持旧版 CanFrame.Index 语义。</summary>
    public string Index => _index1Based ??= (RowNumber + 1).ToString(CultureInfo.InvariantCulture);

    public string SourceFileName => _sourceFile ??= _index.SourceFileName(RowNumber);

    public long TimestampUs => _index.TimestampsUs[RowNumber];

    public string Time => _time ??= FrameFormat.FormatTimestamp(TimestampUs);

    public string Channel => _channel ??= _index.Channels[RowNumber].ToString(CultureInfo.InvariantCulture);

    public uint CanId => _index.Ids[RowNumber];

    public string CanIdHex => _id ??= FrameFormat.FormatIdHex(CanId);

    public string Direction => _direction ??= _index.IsTx(RowNumber) ? "Tx" : "Rx";

    public bool IsFd => _index.IsFd(RowNumber);

    public string Length => _length ??= _index.Lengths[RowNumber].ToString(CultureInfo.InvariantCulture);

    public string Data => _data ??= _index.FormatPayload(RowNumber);

    public override string ToString() =>
        $"{Time} {Channel} {CanIdHex} {Direction} {Length} {Data}";
}
