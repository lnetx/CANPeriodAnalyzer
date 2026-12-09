using CANPeriodAnalyzer.Core.Columnar;

namespace CANPeriodAnalyzer.Core.Parsing;

/// <summary>
/// 共享的列写入器：所有文件都追加到同一组构建器上，
/// 避免「先建单文件列、再逐帧搬进总列」的中间副本。
/// </summary>
internal sealed class ColumnWriter
{
    public ChunkedBuilder<long> Timestamps { get; } = new();

    public ChunkedBuilder<uint> Ids { get; } = new();

    public ChunkedBuilder<byte> Channels { get; } = new();

    public ChunkedBuilder<byte> Lengths { get; } = new();

    public ChunkedBuilder<byte> Flags { get; } = new();

    public ChunkedBuilder<byte> SourceFiles { get; } = new();

    public ChunkedBuilder<ulong> PayloadQwords { get; } = new();

    public ChunkedBuilder<long>? PayloadExtraOffsets { get; private set; }

    public ChunkedBuilder<byte>? PayloadExtraArena { get; private set; }

    public ChunkedBuilder<long>? LineOffsets { get; private set; }

    public int RowCount => Timestamps.Count;

    public PayloadMode Mode { get; }

    public ColumnWriter(PayloadMode mode)
    {
        Mode = mode;
        if (mode == PayloadMode.LazyFile)
        {
            LineOffsets = new ChunkedBuilder<long>();
        }
    }

    /// <summary>写入一条帧的所有标量列。</summary>
    public void Append(
        long timestampUs,
        uint id,
        byte channel,
        byte length,
        byte flags,
        int fileIndex)
    {
        Timestamps.Add(timestampUs);
        Ids.Add(id);
        Channels.Add(channel);
        Lengths.Add(length);
        Flags.Add(flags);
        SourceFiles.Add((byte)Math.Min(fileIndex, byte.MaxValue));
    }

    /// <summary>Inline 模式写入 payload（前 8 字节打包，超出进 arena）。</summary>
    /// <param name="inlineBytes">该帧的前 min(length, 8) 个字节。</param>
    /// <param name="extraBytes">该帧 length &gt; 8 时的额外字节；否则为空。</param>
    public void AppendPayload(ReadOnlySpan<byte> inlineBytes, ReadOnlySpan<byte> extraBytes = default)
    {
        if (Mode == PayloadMode.LazyFile)
        {
            return;
        }

        ulong qword = 0;
        int count = Math.Min(inlineBytes.Length, 8);
        for (int i = 0; i < count; i++)
        {
            qword |= (ulong)inlineBytes[i] << (i * 8);
        }

        PayloadQwords.Add(qword);

        if (extraBytes.IsEmpty)
        {
            // 只有「溢出表已存在」时才需要补 -1，保持与行号对齐
            PayloadExtraOffsets?.Add(-1);
            return;
        }

        EnsureExtraBuilders();
        PayloadExtraOffsets!.Add(PayloadExtraArena!.Count);
        PayloadExtraArena.AddRange(extraBytes);
    }

    public void AppendLineOffset(long offset) => LineOffsets?.Add(offset);

    /// <summary>
    /// 收尾：若中途才出现 FD 帧，需要把此前所有行补 -1，
    /// 保证 PayloadExtraOffsets 与行号对齐。
    /// </summary>
    public void Seal()
    {
        if (Mode == PayloadMode.LazyFile || PayloadExtraOffsets is null)
        {
            return;
        }

        while (PayloadExtraOffsets.Count < RowCount)
        {
            PayloadExtraOffsets.Add(-1);
        }
    }

    public CanLogIndex Build(IReadOnlyList<FileRange> fileRanges, IReadOnlyList<string> headerLines)
    {
        Seal();

        bool isInline = Mode == PayloadMode.Inline;
        return new CanLogIndex(
            Mode,
            Timestamps.Build(),
            Ids.Build(),
            Channels.Build(),
            Lengths.Build(),
            Flags.Build(),
            SourceFiles.Build(),
            isInline ? PayloadQwords.Build() : null,
            isInline ? PayloadExtraOffsets?.Build() : null,
            isInline ? PayloadExtraArena?.Build() : null,
            isInline ? null : LineOffsets?.Build(),
            fileRanges,
            headerLines);
    }

    /// <summary>
    /// 首次出现 length &gt; 8 的帧时创建溢出表，并把此前所有行补 -1，
    /// 保证偏移表行号与 payload 行号始终一致。
    /// </summary>
    private void EnsureExtraBuilders()
    {
        if (PayloadExtraOffsets is not null)
        {
            return;
        }

        PayloadExtraOffsets = new ChunkedBuilder<long>();
        PayloadExtraArena = new ChunkedBuilder<byte>();

        for (int i = 0; i < PayloadQwords.Count - 1; i++)
        {
            PayloadExtraOffsets.Add(-1);
        }
    }
}
