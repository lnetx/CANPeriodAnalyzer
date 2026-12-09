using CANPeriodAnalyzer.Core.Columnar;

namespace CANPeriodAnalyzer.Core.Parsing;

/// <summary>
/// LazyFile 模式的单行 payload 提取入口：与批量构建共用同一套方言判定，
/// 保证「驻留读到的字节」与「按需读到的字节」完全一致。
/// </summary>
internal static class ScratchTokenizer
{
    public const int MaxTokens = LineParser.MaxTokens;

    public static int ExtractPayload(ReadOnlySpan<byte> line, Span<Range> tokens, Span<byte> destination)
    {
        int tokenCount = LineParser.Tokenize(line, tokens);
        if (tokenCount < 6)
        {
            return 0;
        }

        if (!TryParseDialect(line, tokens, tokenCount, out FrameLineData frame, out _))
        {
            return 0;
        }

        return LineParser.ExtractPayload(line, tokens, tokenCount, frame, destination);
    }

    /// <summary>
    /// 统一方言判定，供批量构建与 Lazy 单行解析共用。
    /// 覆盖：Vector CANFD、经典 ASC、周立功「接收/发送」方言。
    /// </summary>
    public static bool TryParseDialect(
        ReadOnlySpan<byte> line,
        Span<Range> tokens,
        int tokenCount,
        out FrameLineData frame,
        out int resolvedTokenCount)
    {
        frame = default;
        resolvedTokenCount = tokenCount;

        if (tokenCount >= 10 && LineParser.TokenEquals(line[tokens[1]], "CANFD"))
        {
            return LineParser.TryParseCanFd(line, tokens, tokenCount, out frame);
        }

        // 经典方言优先；失败后回退到本地化方言（周立功的「接收/发送」）
        if (LooksLikeClassic(tokens, line, tokenCount)
            && LineParser.TryParseClassic(line, tokens, tokenCount, out frame))
        {
            return true;
        }

        return TryParseLocalized(line, tokens, tokenCount, out frame);
    }

    /// <summary>
    /// 经典方言的第 5 列应为单字符 d/r；否则交给本地化方言判定。
    /// 仅做形状检查，真正的字段校验在 TryParseClassic 内完成。
    /// </summary>
    private static bool LooksLikeClassic(Span<Range> tokens, ReadOnlySpan<byte> line, int tokenCount)
    {
        if (tokenCount < 6)
        {
            return false;
        }

        ReadOnlySpan<byte> type = line[tokens[4]];
        if (type.Length != 1)
        {
            return false;
        }

        byte c = type[0];
        return c is (byte)'d' or (byte)'D' or (byte)'r' or (byte)'R';
    }

    /// <summary>
    /// 周立功方言：方向词为多字节「接收 / 发送」，列位为 <c>time ch id 方向 数据/远程 len data...</c>。
    /// 通过扫描方向 token 反推 channel 与 id 的位置，不写死下标。
    /// </summary>
    private static bool TryParseLocalized(
        ReadOnlySpan<byte> line,
        Span<Range> tokens,
        int tokenCount,
        out FrameLineData frame)
    {
        frame = default;

        int directionIndex = -1;
        bool isTx = false;
        for (int i = 1; i < tokenCount; i++)
        {
            ReadOnlySpan<byte> token = line[tokens[i]];
            if (IsReceiveWord(token))
            {
                directionIndex = i;
                isTx = false;
                break;
            }

            if (IsSendWord(token))
            {
                directionIndex = i;
                isTx = true;
                break;
            }
        }

        if (directionIndex < 2)
        {
            return false;
        }

        if (!LineParser.TryParseTimestamp(line[tokens[0]], out long timestampUs))
        {
            return false;
        }

        if (!LineParser.TryParseId(line[tokens[directionIndex - 1]], out uint id, out bool extended))
        {
            return false;
        }

        if (!LineParser.Utf8TryParseByte(line[tokens[directionIndex - 2]], out byte channel))
        {
            return false;
        }

        int pointer = directionIndex + 1;
        if (pointer < tokenCount && IsDataOrRemoteMarker(line[tokens[pointer]]))
        {
            pointer++;
        }

        if (pointer >= tokenCount || !LineParser.Utf8TryParseByte(line[tokens[pointer]], out byte length))
        {
            return false;
        }

        pointer++;

        CanFrameFlags flags = CanFrameFlags.None;
        if (extended)
        {
            flags |= CanFrameFlags.Extended;
        }

        if (isTx)
        {
            flags |= CanFrameFlags.Tx;
        }

        if (length > 8)
        {
            flags |= CanFrameFlags.Fd;
        }

        frame = new FrameLineData
        {
            TimestampUs = timestampUs,
            Id = id,
            Length = length,
            Channel = channel,
            Flags = flags,
            DataTokenIndex = pointer,
            DataTokenCount = Math.Min(length, tokenCount - pointer),
        };
        return true;
    }

    private static bool IsDataOrRemoteMarker(ReadOnlySpan<byte> token)
    {
        if (token.Length != 1)
        {
            return false;
        }

        byte c = token[0];
        return c is (byte)'d' or (byte)'D' or (byte)'r' or (byte)'R';
    }

    /// <summary>「接收」的 UTF-8 编码。</summary>
    private static ReadOnlySpan<byte> ReceiveWord => [0xE6, 0x8E, 0xA5, 0xE6, 0x94, 0xB6];

    /// <summary>「发送」的 UTF-8 编码。</summary>
    private static ReadOnlySpan<byte> SendWord => [0xE5, 0x8F, 0x91, 0xE9, 0x80, 0x81];

    private static bool IsReceiveWord(ReadOnlySpan<byte> token) => token.SequenceEqual(ReceiveWord);

    private static bool IsSendWord(ReadOnlySpan<byte> token) => token.SequenceEqual(SendWord);
}
