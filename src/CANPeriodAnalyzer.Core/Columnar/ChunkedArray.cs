using System.Runtime.CompilerServices;

namespace CANPeriodAnalyzer.Core.Columnar;

/// <summary>
/// 分块数组：避免单个数组超过 2GB 上限，也避免大对象堆碎片。
/// 每块 1M 个元素，索引 O(1)：<c>chunk = index &gt;&gt; 20, offset = index &amp; 0xFFFFF</c>。
/// </summary>
public sealed class ChunkedArray<T> where T : struct
{
    public const int ChunkShift = 20;
    public const int ChunkSize = 1 << ChunkShift;
    public const int ChunkMask = ChunkSize - 1;

    private readonly T[][] _chunks;

    internal ChunkedArray(T[][] chunks, int count)
    {
        _chunks = chunks;
        Count = count;
    }

    public int Count { get; }

    public int ChunkCount => _chunks.Length;

    public T this[int index]
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            if ((uint)index >= (uint)Count)
            {
                ThrowOutOfRange(index);
            }

            return _chunks[index >> ChunkShift][index & ChunkMask];
        }
    }

    public T[] GetChunk(int chunkIndex) => _chunks[chunkIndex];

    public ReadOnlySpan<T> GetChunkSpan(int chunkIndex)
    {
        int start = chunkIndex << ChunkShift;
        return new ReadOnlySpan<T>(_chunks[chunkIndex], 0, Math.Min(ChunkSize, Count - start));
    }

    public long Bytes => (long)Count * Unsafe.SizeOf<T>();

    /// <summary>从逻辑索引 sourceIndex 起复制 destination.Length 个元素，可跨块。</summary>
    public void CopyTo(int sourceIndex, Span<T> destination)
    {
        if (sourceIndex < 0 || sourceIndex > Count || destination.Length > Count - sourceIndex)
        {
            throw new ArgumentOutOfRangeException(nameof(sourceIndex), "复制范围超出数组");
        }

        int index = sourceIndex;
        while (destination.Length > 0)
        {
            int chunkIndex = index >> ChunkShift;
            int offset = index & ChunkMask;
            T[] chunk = _chunks[chunkIndex];
            int take = Math.Min(destination.Length, chunk.Length - offset);
            chunk.AsSpan(offset, take).CopyTo(destination);
            destination = destination[take..];
            index += take;
        }
    }

    public T[] ToArray()
    {
        var result = new T[Count];
        int copied = 0;
        for (int c = 0; c < _chunks.Length; c++)
        {
            T[] chunk = _chunks[c];
            Array.Copy(chunk, 0, result, copied, chunk.Length);
            copied += chunk.Length;
        }

        return result;
    }

    public void Clear() => Array.Clear(_chunks);

    private static void ThrowOutOfRange(int index) =>
        throw new ArgumentOutOfRangeException(nameof(index), index, $"索引超出范围 [0, {typeof(T).Name} count)");
}

/// <summary>可增长的 <see cref="ChunkedArray{T}"/> 构建器。</summary>
public sealed class ChunkedBuilder<T> where T : struct
{
    private readonly List<T[]> _chunks = [];
    private int _count;

    public int Count => _count;

    public void Add(T value)
    {
        int chunk = _count >> ChunkedArray<T>.ChunkShift;
        if (chunk == _chunks.Count)
        {
            _chunks.Add(new T[ChunkedArray<T>.ChunkSize]);
        }

        _chunks[chunk][_count & ChunkedArray<T>.ChunkMask] = value;
        _count++;
    }

    public void AddRange(ReadOnlySpan<T> values)
    {
        while (!values.IsEmpty)
        {
            int chunk = _count >> ChunkedArray<T>.ChunkShift;
            if (chunk == _chunks.Count)
            {
                _chunks.Add(new T[ChunkedArray<T>.ChunkSize]);
            }

            int offset = _count & ChunkedArray<T>.ChunkMask;
            int take = Math.Min(values.Length, ChunkedArray<T>.ChunkSize - offset);
            values[..take].CopyTo(_chunks[chunk].AsSpan(offset, take));
            _count += take;
            values = values[take..];
        }
    }

    public ChunkedArray<T> Build()
    {
        if (_count == 0)
        {
            return new ChunkedArray<T>([], 0);
        }

        T[][] chunks = _chunks.ToArray();
        int usedInLast = ((_count - 1) & ChunkedArray<T>.ChunkMask) + 1;
        if (usedInLast < chunks[^1].Length)
        {
            var trimmed = new T[usedInLast];
            Array.Copy(chunks[^1], trimmed, usedInLast);
            chunks[^1] = trimmed;
        }

        return new ChunkedArray<T>(chunks, _count);
    }
}
