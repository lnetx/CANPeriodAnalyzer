using System.Collections;
using CANPeriodAnalyzer.Core.Columnar;
using CANPeriodAnalyzer.Core.Parsing;
using CANPeriodAnalyzer.Core.Query;

namespace CANPeriodAnalyzer.Tests;

public sealed class FrameVirtualListTests
{
    private static CanLogIndex BuildIndex(int frameCount)
    {
        var lines = new List<string>();
        for (int i = 0; i < frameCount; i++)
        {
            lines.Add($"{i * 0.01:F6} 1 {0x100 + (i % 3):X} Rx d 1 {i % 256:X2}");
        }

        var fixture = new AscFixture([.. lines]);
        try
        {
            var builder = new LogIndexBuilder(PayloadMode.Inline);
            builder.AddFile(fixture.FilePath, null, CancellationToken.None);
            return builder.Build();
        }
        finally
        {
            fixture.Dispose();
        }
    }

    [Fact]
    public void FullView_CountMatchesIndex()
    {
        CanLogIndex index = BuildIndex(50);
        try
        {
            var view = new FrameVirtualList(index);

            Assert.Equal(50, view.Count);
            Assert.Equal(index.Count, view.Count);
            Assert.Equal(0u, view[0].CanId - 0x100);
        }
        finally
        {
            index.Dispose();
        }
    }

    [Fact]
    public void FilteredView_MapsOriginalRows()
    {
        CanLogIndex index = BuildIndex(30);
        try
        {
            int[] rows = [5, 10, 20];
            var view = new FrameVirtualList(index, rows);

            Assert.Equal(3, view.Count);
            Assert.Equal(5, view.GetOriginalRow(0));
            Assert.Equal(20, view.GetOriginalRow(2));
            Assert.Equal(5, view[0].RowNumber);
            Assert.Equal("6", view[0].Index);
        }
        finally
        {
            index.Dispose();
        }
    }

    [Fact]
    public void IndexOf_IsConstantTimeByOwnerIdentity()
    {
        CanLogIndex index = BuildIndex(20);
        try
        {
            var viewA = new FrameVirtualList(index);
            var viewB = new FrameVirtualList(index);

            CanFrameRow row = viewA[7];

            // 归属判断靠 Owner 引用比较：同一行对象只在创建它的视图里可定位
            Assert.Equal(7, viewA.IndexOf(row));
            Assert.Equal(-1, viewB.IndexOf(row));

            // 枚举器每次都会新建行对象，因此按引用相等无法找到同一实例
            Assert.NotSame(row, viewA[7]);
        }
        finally
        {
            index.Dispose();
        }
    }

    [Fact]
    public void IndexOfRow_UsesBinarySearchOnFilteredView()
    {
        CanLogIndex index = BuildIndex(100);
        try
        {
            int[] rows = [0, 10, 20, 40, 80];
            var filtered = new FrameVirtualList(index, rows);

            Assert.Equal(0, filtered.IndexOfRow(0));
            Assert.Equal(2, filtered.IndexOfRow(20));
            Assert.Equal(4, filtered.IndexOfRow(80));
            Assert.Equal(-1, filtered.IndexOfRow(30));
            Assert.Equal(-1, filtered.IndexOfRow(-1));

            var full = new FrameVirtualList(index);
            Assert.Equal(42, full.IndexOfRow(42));
            Assert.Equal(-1, full.IndexOfRow(100));
        }
        finally
        {
            index.Dispose();
        }
    }

    [Fact]
    public void NonGenericIndexer_ReturnsFrameRow()
    {
        CanLogIndex index = BuildIndex(5);
        try
        {
            IList list = new FrameVirtualList(index);

            Assert.True(list.IsFixedSize);
            Assert.True(list.IsReadOnly);
            Assert.IsType<CanFrameRow>(list[0]);
        }
        finally
        {
            index.Dispose();
        }
    }

    [Fact]
    public void Mutation_IsRejected()
    {
        CanLogIndex index = BuildIndex(5);
        try
        {
            IList list = new FrameVirtualList(index);

            Assert.Throws<NotSupportedException>(() => list.Add(new CanFrameRow(index, 0)));
            Assert.Throws<NotSupportedException>(() => list.RemoveAt(0));
            Assert.Throws<NotSupportedException>(() => list.Clear());
            Assert.Throws<NotSupportedException>(() => list[0] = new CanFrameRow(index, 0));
        }
        finally
        {
            index.Dispose();
        }
    }

    [Fact]
    public void Highlight_IsIndexedByOriginalRow()
    {
        CanLogIndex index = BuildIndex(10);
        try
        {
            var highlight = new BitArray(index.Count);
            highlight[3] = true;
            highlight[7] = true;

            var filtered = new FrameVirtualList(index, [3, 5, 7], highlight);

            Assert.True(filtered[0].IsHighlighted);
            Assert.False(filtered[1].IsHighlighted);
            Assert.True(filtered[2].IsHighlighted);
        }
        finally
        {
            index.Dispose();
        }
    }

    [Fact]
    public void RowFields_AreFormattedLazily()
    {
        CanLogIndex index = BuildIndex(3);
        try
        {
            var view = new FrameVirtualList(index);
            CanFrameRow row = view[1];

            Assert.Equal("2", row.Index);
            Assert.Equal("1", row.Channel);
            Assert.Equal("Rx", row.Direction);
            Assert.Equal("0.010000", row.Time);
            Assert.Equal("1", row.Length);
            Assert.Equal("01", row.Data);
            Assert.Equal("0x101", row.CanIdHex);
        }
        finally
        {
            index.Dispose();
        }
    }
}
