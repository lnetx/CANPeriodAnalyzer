namespace CANPeriodAnalyzer.Core.Columnar;

public enum PayloadMode
{
    /// <summary>payload 驻留内存：前 8 字节内联，超出部分放 arena。</summary>
    Inline,

    /// <summary>只存行偏移，payload 显示时按需读原文件（仅 ASC）。</summary>
    LazyFile,
}

/// <summary>一个输入文件在全局行号空间中的区间（左闭右开）。</summary>
public readonly record struct FileRange(int FileIndex, string FilePath, int StartRow, int FrameCount)
{
    public int EndRow => StartRow + FrameCount;
}

/// <summary>
/// 列式 CAN 日志索引：所有字段按列存储为定长数组，不产生每帧对象。
/// 基础列固定 16 B/帧（时间戳 8 + ID 4 + 通道 1 + 长度 1 + 标志 1 + 来源文件 1）。
/// </summary>
public sealed class CanLogIndex : IDisposable
{
    private readonly ChunkedArray<ulong>? _payloadQwords;
    private readonly ChunkedArray<long>? _payloadExtraOffsets;
    private readonly ChunkedArray<byte>? _payloadExtraArena;
    private readonly LazyLinePayloadReader? _lazyReader;

    internal CanLogIndex(
        PayloadMode mode,
        ChunkedArray<long> timestampsUs,
        ChunkedArray<uint> ids,
        ChunkedArray<byte> channels,
        ChunkedArray<byte> lengths,
        ChunkedArray<byte> flags,
        ChunkedArray<byte> sourceFiles,
        ChunkedArray<ulong>? payloadQwords,
        ChunkedArray<long>? payloadExtraOffsets,
        ChunkedArray<byte>? payloadExtraArena,
        ChunkedArray<long>? lineOffsets,
        IReadOnlyList<FileRange> fileRanges,
        IReadOnlyList<string> headerLines)
    {
        Mode = mode;
        TimestampsUs = timestampsUs;
        Ids = ids;
        Channels = channels;
        Lengths = lengths;
        Flags = flags;
        SourceFiles = sourceFiles;
        _payloadQwords = payloadQwords;
        _payloadExtraOffsets = payloadExtraOffsets;
        _payloadExtraArena = payloadExtraArena;
        FileRanges = fileRanges;
        HeaderLines = headerLines;

        Count = timestampsUs.Count;
        if (mode == PayloadMode.LazyFile && lineOffsets is not null && fileRanges.Count > 0)
        {
            _lazyReader = new LazyLinePayloadReader(fileRanges, lineOffsets);
        }
    }

    public PayloadMode Mode { get; }

    public int Count { get; }

    public ChunkedArray<long> TimestampsUs { get; }

    public ChunkedArray<uint> Ids { get; }

    public ChunkedArray<byte> Channels { get; }

    public ChunkedArray<byte> Lengths { get; }

    public ChunkedArray<byte> Flags { get; }

    public ChunkedArray<byte> SourceFiles { get; }

    public IReadOnlyList<FileRange> FileRanges { get; }

    public IReadOnlyList<string> HeaderLines { get; }

    public bool IsExtended(int row) => (Flags[row] & (byte)CanFrameFlags.Extended) != 0;

    public bool IsTx(int row) => (Flags[row] & (byte)CanFrameFlags.Tx) != 0;

    public bool IsRemote(int row) => (Flags[row] & (byte)CanFrameFlags.Remote) != 0;

    public bool IsFd(int row) => (Flags[row] & (byte)CanFrameFlags.Fd) != 0;

    public string SourceFileName(int row)
    {
        int fileIndex = SourceFiles[row];
        return (uint)fileIndex < (uint)FileRanges.Count
            ? Path.GetFileName(FileRanges[fileIndex].FilePath)
            : string.Empty;
    }

    /// <summary>把某一行的 payload 复制到 destination，返回实际写入的字节数。</summary>
    public int GetPayload(int row, Span<byte> destination)
    {
        if ((uint)row >= (uint)Count)
        {
            throw new ArgumentOutOfRangeException(nameof(row));
        }

        int length = Lengths[row];
        if (length == 0)
        {
            return 0;
        }

        int limit = Math.Min(length, destination.Length);
        if (_payloadQwords is not null)
        {
            ulong qword = _payloadQwords[row];
            int inlineBytes = Math.Min(limit, 8);
            for (int i = 0; i < inlineBytes; i++)
            {
                destination[i] = (byte)(qword >> (i * 8));
            }

            if (length > 8 && _payloadExtraOffsets is not null && _payloadExtraArena is not null)
            {
                long offset = _payloadExtraOffsets[row];
                if (offset >= 0)
                {
                    int extraLength = Math.Min(limit - 8, length - 8);
                    if (extraLength > 0)
                    {
                        _payloadExtraArena.CopyTo(checked((int)offset), destination.Slice(8, extraLength));
                    }
                }
            }

            return limit;
        }

        return _lazyReader?.ReadPayload(row, SourceFiles[row], destination[..limit]) ?? 0;
    }

    public string FormatPayload(int row)
    {
        Span<byte> buffer = stackalloc byte[64];
        int length = GetPayload(row, buffer);
        return FrameFormat.FormatData(buffer[..length]);
    }

    public bool PayloadContains(int row, ReadOnlySpan<byte> pattern)
    {
        if (pattern.IsEmpty)
        {
            return true;
        }

        Span<byte> buffer = stackalloc byte[64];
        int length = GetPayload(row, buffer);
        return buffer[..length].IndexOf(pattern) >= 0;
    }

    /// <summary>索引本身占用的托管内存（逻辑字节数，不含少量数组头）。</summary>
    public long IndexBytes
    {
        get
        {
            long bytes = TimestampsUs.Bytes
                + Ids.Bytes
                + Channels.Bytes
                + Lengths.Bytes
                + Flags.Bytes
                + SourceFiles.Bytes;

            if (_payloadQwords is not null)
            {
                bytes += _payloadQwords.Bytes;
            }

            if (_payloadExtraOffsets is not null)
            {
                bytes += _payloadExtraOffsets.Bytes;
            }

            if (_payloadExtraArena is not null)
            {
                bytes += _payloadExtraArena.Bytes;
            }

            if (_lazyReader is not null)
            {
                bytes += _lazyReader.LineOffsets.Bytes;
            }

            return bytes;
        }
    }

    /// <summary>平均每帧字节数，供状态栏展示。</summary>
    public double BytesPerFrame => Count == 0 ? 0 : (double)IndexBytes / Count;

    /// <summary>
    /// 释放 LazyFile 的文件句柄并清空所有块引用。
    /// 调用前必须先让 UI 释放 ItemsSource，否则残留行对象再访问列会读到已清空的块。
    /// </summary>
    public void Dispose()
    {
        _lazyReader?.Dispose();
        _payloadQwords?.Clear();
        _payloadExtraOffsets?.Clear();
        _payloadExtraArena?.Clear();
        TimestampsUs.Clear();
        Ids.Clear();
        Channels.Clear();
        Lengths.Clear();
        Flags.Clear();
        SourceFiles.Clear();
    }
}
