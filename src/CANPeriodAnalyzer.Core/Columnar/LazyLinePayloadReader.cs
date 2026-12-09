using Microsoft.Win32.SafeHandles;
using CANPeriodAnalyzer.Core.Parsing;

namespace CANPeriodAnalyzer.Core.Columnar;

/// <summary>
/// LazyFile 模式的 payload 读取器：只保存每行在文件中的偏移，
/// 真正需要显示某一行时用 RandomAccess.Read 从原文件读一小段并解析。
/// </summary>
internal sealed class LazyLinePayloadReader : IDisposable
{
    private readonly Dictionary<int, FileHandle> _handles = [];
    private readonly IReadOnlyList<FileRange> _fileRanges;

    public LazyLinePayloadReader(IReadOnlyList<FileRange> fileRanges, ChunkedArray<long> lineOffsets)
    {
        _fileRanges = fileRanges;
        LineOffsets = lineOffsets;
    }

    public ChunkedArray<long> LineOffsets { get; }

    public int ReadPayload(int row, int fileIndex, Span<byte> destination)
    {
        if (!TryGetHandle(fileIndex, out FileHandle? handle))
        {
            return 0;
        }

        long offset = LineOffsets[row];
        if (offset < 0 || offset >= handle.Length)
        {
            return 0;
        }

        Span<byte> buffer = stackalloc byte[1024];
        int available = (int)Math.Min(buffer.Length, handle.Length - offset);
        int read = RandomAccess.Read(handle.Handle, buffer[..available], offset);
        if (read <= 0)
        {
            return 0;
        }

        ReadOnlySpan<byte> line = buffer[..read];
        int newline = line.IndexOf((byte)'\n');
        if (newline >= 0)
        {
            line = line[..newline];
        }

        if (line.Length > 0 && line[^1] == (byte)'\r')
        {
            line = line[..^1];
        }

        Span<Range> tokens = stackalloc Range[ScratchTokenizer.MaxTokens];
        return ScratchTokenizer.ExtractPayload(line, tokens, destination);
    }

    private bool TryGetHandle(int fileIndex, out FileHandle handle)
    {
        if (_handles.TryGetValue(fileIndex, out handle!))
        {
            return true;
        }

        if ((uint)fileIndex >= (uint)_fileRanges.Count)
        {
            return false;
        }

        string path = _fileRanges[fileIndex].FilePath;
        if (!File.Exists(path))
        {
            return false;
        }

        var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite,
            bufferSize: 1,
            FileOptions.RandomAccess);

        handle = new FileHandle(stream, stream.SafeFileHandle, stream.Length);
        _handles[fileIndex] = handle;
        return true;
    }

    public void Dispose()
    {
        foreach (FileHandle handle in _handles.Values)
        {
            handle.Stream.Dispose();
        }

        _handles.Clear();
    }

    private sealed record FileHandle(FileStream Stream, SafeFileHandle Handle, long Length);
}
