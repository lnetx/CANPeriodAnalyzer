using CANPeriodAnalyzer.Core.Columnar;

namespace CANPeriodAnalyzer.Core.Parsing;

/// <summary>
/// ASC 文本日志的列式构建器。逐块读取字节流、在 Span 上解析，全程不产生每行字符串。
/// 支持经典 ASC、Vector CANoe 12.x CANFD、周立功「接收/发送」方言。
/// </summary>
internal static class AschParser
{
    /// <summary>每次从文件读 4 MB；解析一行的 Span 生命周期仅限循环体。</summary>
    private const int ReadBufferSize = 4 << 20;

    private const int ProgressIntervalBytes = 16 << 20;

    /// <summary>把 ASC 文件追加写入共享列写入器，返回该文件的帧数与头部行。</summary>
    public static (int FrameCount, List<string> HeaderLines) AppendTo(
        string filePath,
        ColumnWriter writer,
        int fileIndex,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(filePath);

        var headerLines = new List<string>();
        int frameCount = 0;

        long fileLength = new FileInfo(filePath).Length;
        long lastProgressPosition = 0;

        bool isRelativeTime = false;
        long accumulatedUs = 0;

        using var stream = new FileStream(
            filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite,
            ReadBufferSize,
            FileOptions.SequentialScan);

        var reader = new LineReader(stream, ReadBufferSize);
        Span<Range> tokens = stackalloc Range[LineParser.MaxTokens];
        Span<byte> payload = stackalloc byte[64];
        Span<byte> extra = stackalloc byte[64];

        while (reader.TryReadLine(out ReadOnlySpan<byte> line, out long lineOffset))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (line.IsEmpty)
            {
                continue;
            }

            // ---- 文件头：base / date / timestamps 决定时间戳语义 ----
            if ((line[0] is (byte)'b' or (byte)'B') && StartsWithAscii(line, "base"))
            {
                CaptureHeader(headerLines, line);
                continue;
            }

            if ((line[0] is (byte)'d' or (byte)'D') && StartsWithAscii(line, "date"))
            {
                CaptureHeader(headerLines, line);
                continue;
            }

            if (StartsWithAscii(line, "timestamps"))
            {
                CaptureHeader(headerLines, line);
                if (ContainsAsciiIgnoreCase(line, "relative"))
                {
                    isRelativeTime = true;
                }

                continue;
            }

            if (line[0] is (byte)'/' && line.Length > 1 && line[1] == (byte)'/')
            {
                continue;
            }

            int tokenCount = LineParser.Tokenize(line, tokens);
            if (tokenCount < 6)
            {
                continue;
            }

            if (!ScratchTokenizer.TryParseDialect(line, tokens, tokenCount, out FrameLineData frame, out _))
            {
                continue;
            }

            long timestampUs = frame.TimestampUs;
            if (isRelativeTime)
            {
                accumulatedUs += timestampUs;
                timestampUs = accumulatedUs;
            }

            writer.Append(
                timestampUs,
                frame.Id,
                frame.Channel,
                frame.Length,
                (byte)frame.Flags,
                fileIndex);

            if (writer.Mode == PayloadMode.LazyFile)
            {
                writer.AppendLineOffset(lineOffset);
            }
            else
            {
                int inlineCount = Math.Min(Math.Min(frame.DataTokenCount, 8), frame.Length);
                payload[..inlineCount].Clear();
                for (int i = 0; i < inlineCount; i++)
                {
                    if (!LineParser.TryParseHexByte(line[tokens[frame.DataTokenIndex + i]], out byte value))
                    {
                        break;
                    }

                    payload[i] = value;
                }

                if (frame.Length > 8)
                {
                    int extraLength = frame.Length - 8;
                    extra[..extraLength].Clear();
                    int copy = Math.Max(0, Math.Min(extraLength, frame.DataTokenCount - 8));
                    for (int i = 0; i < copy; i++)
                    {
                        if (!LineParser.TryParseHexByte(line[tokens[frame.DataTokenIndex + 8 + i]], out byte value))
                        {
                            break;
                        }

                        extra[i] = value;
                    }

                    writer.AppendPayload(payload[..inlineCount], extra[..extraLength]);
                }
                else
                {
                    writer.AppendPayload(payload[..inlineCount]);
                }
            }

            frameCount++;

            if (progress is not null && reader.Position - lastProgressPosition > ProgressIntervalBytes)
            {
                lastProgressPosition = reader.Position;
                progress.Report(fileLength == 0 ? 1d : Math.Min(1d, (double)reader.Position / fileLength));
            }
        }

        progress?.Report(1d);
        return (frameCount, headerLines);
    }

    private static void CaptureHeader(List<string> headerLines, ReadOnlySpan<byte> line)
    {
        if (headerLines.Count >= 32)
        {
            return;
        }

        headerLines.Add(System.Text.Encoding.UTF8.GetString(line));
    }

    private static bool StartsWithAscii(ReadOnlySpan<byte> line, string prefix)
    {
        if (line.Length < prefix.Length)
        {
            return false;
        }

        for (int i = 0; i < prefix.Length; i++)
        {
            byte value = line[i];
            if (value is >= (byte)'A' and <= (byte)'Z')
            {
                value += 32;
            }

            if (value != (byte)prefix[i])
            {
                return false;
            }
        }

        return true;
    }

    private static bool ContainsAsciiIgnoreCase(ReadOnlySpan<byte> line, string text)
    {
        if (text.Length == 0 || line.Length < text.Length)
        {
            return false;
        }

        int limit = line.Length - text.Length;
        for (int start = 0; start <= limit; start++)
        {
            bool matched = true;
            for (int i = 0; i < text.Length; i++)
            {
                byte value = line[start + i];
                if (value is >= (byte)'A' and <= (byte)'Z')
                {
                    value += 32;
                }

                if (value != (byte)text[i])
                {
                    matched = false;
                    break;
                }
            }

            if (matched)
            {
                return true;
            }
        }

        return false;
    }
}
