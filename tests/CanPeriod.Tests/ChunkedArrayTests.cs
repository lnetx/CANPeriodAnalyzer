using CANPeriodAnalyzer.Core.Columnar;

namespace CANPeriodAnalyzer.Tests;

public sealed class ChunkedArrayTests
{
    [Fact]
    public void AddAndRead_AcrossChunkBoundary()
    {
        var builder = new ChunkedBuilder<long>();
        const int total = ChunkedArray<long>.ChunkSize + 16;
        for (int i = 0; i < total; i++)
        {
            builder.Add(i * 10L);
        }

        ChunkedArray<long> array = builder.Build();

        Assert.Equal(total, array.Count);
        Assert.Equal(2, array.ChunkCount);
        Assert.Equal(0L, array[0]);
        Assert.Equal((ChunkedArray<long>.ChunkSize - 1) * 10L, array[ChunkedArray<long>.ChunkSize - 1]);
        Assert.Equal(ChunkedArray<long>.ChunkSize * 10L, array[ChunkedArray<long>.ChunkSize]);
        Assert.Equal((total - 1) * 10L, array[total - 1]);
    }

    [Fact]
    public void Build_TrimsLastChunk()
    {
        var builder = new ChunkedBuilder<byte>();
        for (int i = 0; i < 10; i++)
        {
            builder.Add((byte)i);
        }

        ChunkedArray<byte> array = builder.Build();

        Assert.Equal(10, array.Count);
        Assert.Equal(1, array.ChunkCount);
        Assert.Equal(10, array.GetChunk(0).Length);
    }

    [Fact]
    public void Indexer_OutOfRange_Throws()
    {
        var builder = new ChunkedBuilder<byte>();
        builder.Add(1);
        ChunkedArray<byte> array = builder.Build();

        Assert.Throws<ArgumentOutOfRangeException>(() => _ = array[1]);
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = array[-1]);
    }

    [Fact]
    public void CopyTo_SpansChunks()
    {
        var builder = new ChunkedBuilder<byte>();
        const int total = ChunkedArray<byte>.ChunkSize + 8;
        for (int i = 0; i < total; i++)
        {
            builder.Add((byte)(i % 251));
        }

        ChunkedArray<byte> array = builder.Build();

        // 从倒数第 4 个元素起读 12 字节：跨越两块边界
        Span<byte> destination = stackalloc byte[12];
        array.CopyTo(ChunkedArray<byte>.ChunkSize - 4, destination);

        for (int i = 0; i < destination.Length; i++)
        {
            int expectedIndex = ChunkedArray<byte>.ChunkSize - 4 + i;
            Assert.Equal((byte)(expectedIndex % 251), destination[i]);
        }
    }

    [Fact]
    public void AddRange_BulkAppend()
    {
        var builder = new ChunkedBuilder<byte>();
        ReadOnlySpan<byte> values = [1, 2, 3, 4, 5];
        builder.AddRange(values);
        builder.AddRange(values);

        ChunkedArray<byte> array = builder.Build();

        Assert.Equal(10, array.Count);
        Assert.Equal(1, array[0]);
        Assert.Equal(5, array[4]);
        Assert.Equal(1, array[5]);
    }

    [Fact]
    public void EmptyBuilder_BuildsEmptyArray()
    {
        var builder = new ChunkedBuilder<long>();
        ChunkedArray<long> array = builder.Build();

        Assert.Equal(0, array.Count);
        Assert.Equal(0, array.ChunkCount);
        Assert.Equal(0, array.Bytes);
    }
}
