namespace CANPeriodAnalyzer.Core.Parsing;

/// <summary>按行读取字节流，返回的 Span 在下一次调用前有效。</summary>
internal sealed class LineReader
{
    private readonly Stream _stream;
    private readonly byte[] _buffer;
    private int _position;
    private int _end;
    private long _consumed;

    public LineReader(Stream stream, int bufferSize)
    {
        _stream = stream;
        _buffer = new byte[bufferSize];
    }

    /// <summary>当前已消费到的绝对字节位置。</summary>
    public long Position => _consumed + _position;

    public bool TryReadLine(out ReadOnlySpan<byte> line, out long lineOffset)
    {
        while (true)
        {
            if (_end > _position)
            {
                int index = Array.IndexOf(_buffer, (byte)'\n', _position, _end - _position);
                if (index >= 0)
                {
                    int start = _position;
                    int length = index - start;
                    lineOffset = _consumed + start;
                    _position = index + 1;
                    if (length > 0 && _buffer[start + length - 1] == (byte)'\r')
                    {
                        length--;
                    }

                    line = new ReadOnlySpan<byte>(_buffer, start, length);
                    return true;
                }
            }

            if (_position > 0)
            {
                int remaining = _end - _position;
                if (remaining > 0)
                {
                    Buffer.BlockCopy(_buffer, _position, _buffer, 0, remaining);
                }

                _consumed += _position;
                _end = remaining;
                _position = 0;
            }

            if (_end == _buffer.Length)
            {
                lineOffset = _consumed;
                line = new ReadOnlySpan<byte>(_buffer, 0, _end);
                _position = _end;
                return true;
            }

            int read = _stream.Read(_buffer, _end, _buffer.Length - _end);
            if (read == 0)
            {
                if (_end > 0)
                {
                    lineOffset = _consumed;
                    line = new ReadOnlySpan<byte>(_buffer, 0, _end);
                    _position = _end;
                    return true;
                }

                line = default;
                lineOffset = -1;
                return false;
            }

            _end += read;
        }
    }
}
