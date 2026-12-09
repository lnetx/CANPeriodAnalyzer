using System.Collections;
using CANPeriodAnalyzer.Core.Columnar;

namespace CANPeriodAnalyzer.Core.Query;

/// <summary>
/// 过滤条件：对列式索引做一次线性扫描，产出原始行号数组（int[]），
/// 而不是从文件重新解析、也不是 LINQ 逐条装箱。
/// </summary>
public sealed class FrameFilter
{
    public static readonly FrameFilter Empty = new();

    /// <summary>多 ID 集合（现状支持的 "0x101 0x181，7bb; 0x2A0" 语法解析结果）。</summary>
    public IReadOnlyCollection<uint>? Ids { get; init; }

    public byte? Channel { get; init; }

    /// <summary>来源文件下标（0 基）。</summary>
    public byte? SourceFile { get; init; }

    public long? FromUs { get; init; }

    public long? ToUs { get; init; }

    public byte[]? PayloadContains { get; init; }

    public bool IsEmpty =>
        (Ids is null || Ids.Count == 0) &&
        Channel is null &&
        SourceFile is null &&
        FromUs is null &&
        ToUs is null &&
        (PayloadContains is null || PayloadContains.Length == 0);

    /// <summary>返回匹配的原始行号；无过滤条件时返回 null（表示全量视图）。</summary>
    public int[]? Execute(CanLogIndex index, CancellationToken cancellationToken = default)
    {
        if (IsEmpty)
        {
            return null;
        }

        if (PayloadContains is { Length: > 0 } pattern)
        {
            return ScanPayload(index, pattern, cancellationToken);
        }

        return ScanScalar(index, cancellationToken);
    }

    /// <summary>把过滤结果转成按原始行号索引的位图，供高亮使用（每行 1 bit）。</summary>
    public BitArray ExecuteMask(CanLogIndex index, CancellationToken cancellationToken = default)
    {
        var mask = new BitArray(index.Count);
        int[]? rows = Execute(index, cancellationToken);
        if (rows is null)
        {
            mask.SetAll(true);
            return mask;
        }

        foreach (int row in rows)
        {
            mask[row] = true;
        }

        return mask;
    }

    private int[] ScanScalar(CanLogIndex index, CancellationToken cancellationToken)
    {
        bool hasIds = Ids is { Count: > 0 };
        bool singleId = hasIds && Ids!.Count == 1;

        // 快路径：单 ID（汇总行联动的最常见组合）
        if (singleId && Channel is null && SourceFile is null && FromUs is null && ToUs is null)
        {
            return ScanSingleId(index, Ids!.First(), cancellationToken);
        }

        // 快路径：只有来源文件
        if (!hasIds && Channel is null && SourceFile is not null && FromUs is null && ToUs is null)
        {
            return ScanSourceFile(index, SourceFile.Value, cancellationToken);
        }

        // 快路径：来源文件 + 通道（文件下拉 + 汇总行联动的组合）
        if (!hasIds && Channel is not null && SourceFile is not null && FromUs is null && ToUs is null)
        {
            return ScanSourceFileAndChannel(index, SourceFile.Value, Channel.Value, cancellationToken);
        }

        var accumulator = new RowAccumulator(index.Count);
        var idLookup = BuildIdLookup();

        for (int chunk = 0; chunk < index.Ids.ChunkCount; chunk++)
        {
            ReadOnlySpan<uint> idSpan = index.Ids.GetChunkSpan(chunk);
            ReadOnlySpan<byte> channelSpan = index.Channels.GetChunkSpan(chunk);
            ReadOnlySpan<byte> sourceSpan = index.SourceFiles.GetChunkSpan(chunk);
            ReadOnlySpan<long> timeSpan = index.TimestampsUs.GetChunkSpan(chunk);
            int baseRow = chunk * ChunkedArray<uint>.ChunkSize;

            for (int i = 0; i < idSpan.Length; i++)
            {
                if (idLookup is not null && !idLookup.Contains(idSpan[i]))
                {
                    continue;
                }

                if (Channel is byte channel && channelSpan[i] != channel)
                {
                    continue;
                }

                if (SourceFile is byte source && sourceSpan[i] != source)
                {
                    continue;
                }

                if (FromUs is long from && timeSpan[i] < from)
                {
                    continue;
                }

                if (ToUs is long to && timeSpan[i] > to)
                {
                    continue;
                }

                accumulator.Add(baseRow + i);
            }

            cancellationToken.ThrowIfCancellationRequested();
        }

        return accumulator.ToArray();
    }

    private int[] ScanSingleId(CanLogIndex index, uint id, CancellationToken cancellationToken)
    {
        var accumulator = new RowAccumulator(index.Count);
        for (int chunk = 0; chunk < index.Ids.ChunkCount; chunk++)
        {
            ReadOnlySpan<uint> span = index.Ids.GetChunkSpan(chunk);
            int baseRow = chunk * ChunkedArray<uint>.ChunkSize;
            for (int i = 0; i < span.Length; i++)
            {
                if (span[i] == id)
                {
                    accumulator.Add(baseRow + i);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
        }

        return accumulator.ToArray();
    }

    private static int[] ScanSourceFile(CanLogIndex index, byte sourceFile, CancellationToken cancellationToken)
    {
        var accumulator = new RowAccumulator(index.Count);
        for (int chunk = 0; chunk < index.SourceFiles.ChunkCount; chunk++)
        {
            ReadOnlySpan<byte> span = index.SourceFiles.GetChunkSpan(chunk);
            int baseRow = chunk * ChunkedArray<byte>.ChunkSize;
            for (int i = 0; i < span.Length; i++)
            {
                if (span[i] == sourceFile)
                {
                    accumulator.Add(baseRow + i);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
        }

        return accumulator.ToArray();
    }

    private static int[] ScanSourceFileAndChannel(
        CanLogIndex index,
        byte sourceFile,
        byte channel,
        CancellationToken cancellationToken)
    {
        var accumulator = new RowAccumulator(index.Count);
        for (int chunk = 0; chunk < index.SourceFiles.ChunkCount; chunk++)
        {
            ReadOnlySpan<byte> sourceSpan = index.SourceFiles.GetChunkSpan(chunk);
            ReadOnlySpan<byte> channelSpan = index.Channels.GetChunkSpan(chunk);
            int baseRow = chunk * ChunkedArray<byte>.ChunkSize;
            for (int i = 0; i < sourceSpan.Length; i++)
            {
                if (sourceSpan[i] == sourceFile && channelSpan[i] == channel)
                {
                    accumulator.Add(baseRow + i);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
        }

        return accumulator.ToArray();
    }

    private int[] ScanPayload(CanLogIndex index, ReadOnlySpan<byte> pattern, CancellationToken cancellationToken)
    {
        var accumulator = new RowAccumulator(index.Count);
        var idLookup = BuildIdLookup();

        for (int row = 0; row < index.Count; row++)
        {
            if (idLookup is not null && !idLookup.Contains(index.Ids[row]))
            {
                continue;
            }

            if (Channel is byte channel && index.Channels[row] != channel)
            {
                continue;
            }

            if (SourceFile is byte source && index.SourceFiles[row] != source)
            {
                continue;
            }

            if (index.PayloadContains(row, pattern))
            {
                accumulator.Add(row);
            }

            if ((row & 0xFFFFF) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }
        }

        return accumulator.ToArray();
    }

    /// <summary>标准帧（≤0x7FF）用 bool 表 O(1) 查表；扩展帧退化为 HashSet。</summary>
    private IdLookup? BuildIdLookup()
    {
        if (Ids is not { Count: > 0 } ids)
        {
            return null;
        }

        var lookup = new IdLookup();
        foreach (uint id in ids)
        {
            lookup.Add(id);
        }

        return lookup;
    }

    private sealed class IdLookup
    {
        private readonly bool[]? _standard = new bool[0x800];
        private HashSet<uint>? _extended;

        public void Add(uint id)
        {
            if (id <= 0x7FF && _standard is not null)
            {
                _standard[id] = true;
                return;
            }

            _extended ??= [];
            _extended.Add(id);
        }

        public bool Contains(uint id)
        {
            if (id <= 0x7FF && _standard is not null)
            {
                return _standard[id];
            }

            return _extended is not null && _extended.Contains(id);
        }
    }

    /// <summary>
    /// 单遍收集命中行号。初始容量按总行数的 1/16 估算（上限 1M），
    /// 满了按 2 倍扩容；避免 List&lt;int&gt; 的封装开销与双倍峰值。
    /// </summary>
    private struct RowAccumulator
    {
        private int[] _buffer;

        public RowAccumulator(int expectedTotal)
        {
            _buffer = new int[Math.Clamp(expectedTotal / 16, 16, 1 << 20)];
        }

        public int Count { get; private set; }

        public void Add(int row)
        {
            if (Count == _buffer.Length)
            {
                Array.Resize(ref _buffer, _buffer.Length * 2);
            }

            _buffer[Count++] = row;
        }

        public int[] ToArray()
        {
            if (Count == 0)
            {
                return [];
            }

            if (Count != _buffer.Length)
            {
                Array.Resize(ref _buffer, Count);
            }

            return _buffer;
        }
    }
}
