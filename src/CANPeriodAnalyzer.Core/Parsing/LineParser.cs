using CANPeriodAnalyzer.Core.Columnar;

namespace CANPeriodAnalyzer.Core.Parsing;

/// <summary>解析结果：一帧的标量字段 + payload 在 token 数组中的位置。</summary>
internal struct FrameLineData
{
    public long TimestampUs;
    public uint Id;
    public byte Length;
    public byte Channel;
    public CanFrameFlags Flags;

    /// <summary>payload 第一个字节所在的 token 下标。</summary>
    public int DataTokenIndex;

    /// <summary>可用于解析的 payload token 数。</summary>
    public int DataTokenCount;
}

/// <summary>ASC 行解析（经典方言 + Vector CANoe 12.x CANFD + 周立功方言）。</summary>
internal static class LineParser
{
    /// <summary>64 字节 FD 帧 = 9 个头部 token + 64 个数据 token，再留出信号解码列余量。</summary>
    public const int MaxTokens = 160;

    public static int Tokenize(ReadOnlySpan<byte> line, Span<Range> tokens)
    {
        int count = 0;
        int i = 0;
        while (i < line.Length && count < tokens.Length)
        {
            while (i < line.Length && (line[i] == (byte)' ' || line[i] == (byte)'\t'))
            {
                i++;
            }

            if (i >= line.Length)
            {
                break;
            }

            int start = i;
            while (i < line.Length && line[i] != (byte)' ' && line[i] != (byte)'\t')
            {
                i++;
            }

            tokens[count++] = new Range(start, i);
        }

        return count;
    }

    public static bool TryParse(
        ReadOnlySpan<byte> line,
        Span<Range> tokens,
        out FrameLineData frame,
        out int tokenCount)
    {
        frame = default;
        tokenCount = Tokenize(line, tokens);
        if (tokenCount < 6)
        {
            return false;
        }

        // Vector CANoe 12.x: <time> CANFD <ch> <dir> <id> <brs> <esi> <dlcCode> <byteCount> <data...>
        if (tokenCount >= 10 && TokenEquals(line[tokens[1]], "CANFD"))
        {
            return TryParseCanFd(line, tokens, tokenCount, out frame);
        }

        return TryParseClassic(line, tokens, tokenCount, out frame);
    }

    /// <summary>
    /// 经典 ASC：<c>&lt;time&gt; &lt;channel&gt; &lt;id[x]&gt; &lt;Rx|Tx&gt; &lt;d|r&gt; &lt;dlc&gt; &lt;data...&gt;</c>
    /// </summary>
    internal static bool TryParseClassic(
        ReadOnlySpan<byte> line,
        Span<Range> tokens,
        int tokenCount,
        out FrameLineData frame)
    {
        frame = default;

        ReadOnlySpan<byte> type = line[tokens[4]];
        if (type.Length != 1)
        {
            return false;
        }

        byte typeChar = type[0];
        bool remote = typeChar is (byte)'r' or (byte)'R';
        if (!remote && typeChar is not ((byte)'d' or (byte)'D'))
        {
            return false;
        }

        if (!TryParseTimestamp(line[tokens[0]], out long timestampUs))
        {
            return false;
        }

        if (!TryParseId(line[tokens[2]], out uint id, out bool extended))
        {
            return false;
        }

        if (!Utf8TryParseByte(line[tokens[1]], out byte channel))
        {
            return false;
        }

        if (!Utf8TryParseByte(line[tokens[5]], out byte dlc) || dlc > 64)
        {
            return false;
        }

        ReadOnlySpan<byte> direction = line[tokens[3]];
        if (direction.Length == 0)
        {
            return false;
        }

        bool tx = direction[0] is (byte)'T' or (byte)'t';
        if (!tx && direction[0] is not ((byte)'R' or (byte)'r'))
        {
            return false;
        }

        CanFrameFlags flags = CanFrameFlags.None;
        if (extended)
        {
            flags |= CanFrameFlags.Extended;
        }

        if (tx)
        {
            flags |= CanFrameFlags.Tx;
        }

        if (remote)
        {
            flags |= CanFrameFlags.Remote;
        }

        if (dlc > 8)
        {
            flags |= CanFrameFlags.Fd;
        }

        frame = new FrameLineData
        {
            TimestampUs = timestampUs,
            Id = id,
            Length = dlc,
            Channel = channel,
            Flags = flags,
            DataTokenIndex = 6,
            DataTokenCount = remote ? 0 : Math.Min(dlc, tokenCount - 6),
        };
        return true;
    }

    /// <summary>
    /// Vector CANoe 12.x CAN FD：
    /// <c>time CANFD ch dir id [symbolicName] brs esi dlcCode byteCount data... decoded...</c>
    /// 只取 byteCount 个数据 token，后面的信号解码列忽略。
    /// </summary>
    internal static bool TryParseCanFd(
        ReadOnlySpan<byte> line,
        Span<Range> tokens,
        int tokenCount,
        out FrameLineData frame)
    {
        frame = default;

        if (!TryParseTimestamp(line[tokens[0]], out long timestampUs))
        {
            return false;
        }

        if (!Utf8TryParseByte(line[tokens[2]], out byte channel))
        {
            return false;
        }

        ReadOnlySpan<byte> direction = line[tokens[3]];
        if (direction.Length == 0)
        {
            return false;
        }

        bool tx = direction[0] is (byte)'T' or (byte)'t';
        if (!tx && direction[0] is not ((byte)'R' or (byte)'r'))
        {
            return false;
        }

        if (!TryParseId(line[tokens[4]], out uint id, out bool extended))
        {
            return false;
        }

        // 在 ID 之后寻找 <brs><esi><dlcCode><byteCount> 四元组。
        // 某些导出器会在 ID 后插入符号名，所以向后扫描有限窗口，并用 DLC 编码表交叉校验。
        int maxJ = Math.Min(12, tokenCount - 5);
        for (int j = 5; j <= maxJ; j++)
        {
            if (j + 4 > tokenCount)
            {
                break;
            }

            if (!TryParseSmallNumber(line[tokens[j]], 1, out _))
            {
                continue;
            }

            if (!TryParseSmallNumber(line[tokens[j + 1]], 1, out _))
            {
                continue;
            }

            if (!TryParseHexNibble(line[tokens[j + 2]], out int dlcCode) || dlcCode > 15)
            {
                continue;
            }

            if (!TryParseSmallNumber(line[tokens[j + 3]], 64, out int length))
            {
                continue;
            }

            if (length != CanFdLength(dlcCode) || j + 4 + length > tokenCount)
            {
                continue;
            }

            bool valid = true;
            for (int k = 0; k < length; k++)
            {
                if (!TryParseHexByte(line[tokens[j + 4 + k]], out _))
                {
                    valid = false;
                    break;
                }
            }

            if (!valid)
            {
                continue;
            }

            CanFrameFlags flags = CanFrameFlags.Fd;
            if (extended)
            {
                flags |= CanFrameFlags.Extended;
            }

            if (tx)
            {
                flags |= CanFrameFlags.Tx;
            }

            frame = new FrameLineData
            {
                TimestampUs = timestampUs,
                Id = id,
                Length = (byte)length,
                Channel = channel,
                Flags = flags,
                DataTokenIndex = j + 4,
                DataTokenCount = length,
            };
            return true;
        }

        return false;
    }

    /// <summary>CAN FD 的 4 位 DLC 编码到实际字节数：9–15 → 12/16/20/24/32/48/64。</summary>
    public static int CanFdLength(int dlcCode) => dlcCode switch
    {
        <= 8 => dlcCode,
        9 => 12,
        10 => 16,
        11 => 20,
        12 => 24,
        13 => 32,
        14 => 48,
        15 => 64,
        _ => -1,
    };

    public static bool TryParseTimestamp(ReadOnlySpan<byte> text, out long micros)
    {
        micros = 0;
        int i = 0;
        bool negative = false;
        if (i < text.Length && (text[i] == (byte)'-' || text[i] == (byte)'+'))
        {
            negative = text[i] == (byte)'-';
            i++;
        }

        long whole = 0;
        int wholeDigits = 0;
        while (i < text.Length && text[i] >= (byte)'0' && text[i] <= (byte)'9')
        {
            if (wholeDigits == 12)
            {
                return false;
            }

            whole = whole * 10 + (text[i] - (byte)'0');
            wholeDigits++;
            i++;
        }

        if (wholeDigits == 0 || i >= text.Length || text[i] != (byte)'.')
        {
            return false;
        }

        i++;

        int fraction = 0;
        int fractionDigits = 0;
        while (i < text.Length && text[i] >= (byte)'0' && text[i] <= (byte)'9')
        {
            if (fractionDigits < 6)
            {
                fraction = fraction * 10 + (text[i] - (byte)'0');
                fractionDigits++;
            }

            i++;
        }

        if (i != text.Length || fractionDigits == 0)
        {
            return false;
        }

        while (fractionDigits < 6)
        {
            fraction *= 10;
            fractionDigits++;
        }

        long value = whole * 1_000_000 + fraction;
        micros = negative ? -value : value;
        return true;
    }

    public static bool TryParseId(ReadOnlySpan<byte> text, out uint id, out bool extended)
    {
        id = 0;
        extended = false;
        int length = text.Length;
        if (length > 0 && (text[length - 1] == (byte)'x' || text[length - 1] == (byte)'X'))
        {
            extended = true;
            length--;
        }

        if (length is 0 or > 8)
        {
            return false;
        }

        uint value = 0;
        for (int i = 0; i < length; i++)
        {
            int digit = FrameFormat.HexValue(text[i]);
            if (digit < 0)
            {
                return false;
            }

            value = (value << 4) | (uint)digit;
        }

        id = value;
        return true;
    }

    public static bool TryParseHexByte(ReadOnlySpan<byte> text, out byte value)
    {
        value = 0;
        if (text.Length is 0 or > 2)
        {
            return false;
        }

        int v = 0;
        for (int i = 0; i < text.Length; i++)
        {
            int digit = FrameFormat.HexValue(text[i]);
            if (digit < 0)
            {
                return false;
            }

            v = (v << 4) | digit;
        }

        value = (byte)v;
        return true;
    }

    /// <summary>只解析到 destination.Length 个字节；供 LazyFile 按需读一行时使用。</summary>
    public static int ExtractPayload(
        ReadOnlySpan<byte> line,
        Span<Range> tokens,
        int tokenCount,
        in FrameLineData frame,
        Span<byte> destination)
    {
        if ((frame.Flags & CanFrameFlags.Remote) != 0)
        {
            return 0;
        }

        int available = Math.Min(frame.Length, frame.DataTokenCount);
        int length = Math.Min(available, destination.Length);
        int written = 0;
        for (int i = 0; i < length; i++)
        {
            if (!TryParseHexByte(line[tokens[frame.DataTokenIndex + i]], out byte value))
            {
                break;
            }

            destination[i] = value;
            written++;
        }

        return written;
    }

    public static bool TokenEquals(ReadOnlySpan<byte> token, string upperAscii)
    {
        if (token.Length != upperAscii.Length)
        {
            return false;
        }

        for (int i = 0; i < token.Length; i++)
        {
            byte value = token[i];
            if (value is >= (byte)'a' and <= (byte)'z')
            {
                value -= 32;
            }

            if (value != upperAscii[i])
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>匹配 ASCII 大小写不敏感的关键字（如 Rx/Tx/CANFD）。</summary>
    public static bool TokenEqualsAscii(ReadOnlySpan<byte> token, string text)
    {
        if (token.Length != text.Length)
        {
            return false;
        }

        for (int i = 0; i < token.Length; i++)
        {
            byte value = token[i];
            byte expected = (byte)text[i];
            if (value is >= (byte)'a' and <= (byte)'z')
            {
                value -= 32;
            }

            if (expected is >= (byte)'a' and <= (byte)'z')
            {
                expected -= 32;
            }

            if (value != expected)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>把数字 token 解析为 byte；失败返回 false（替代 Utf8Parser，避免额外的 usings 依赖）。</summary>
    public static bool Utf8TryParseByte(ReadOnlySpan<byte> token, out byte value)
    {
        value = 0;
        if (token.IsEmpty || token.Length > 3)
        {
            return false;
        }

        int parsed = 0;
        foreach (byte c in token)
        {
            if (c < (byte)'0' || c > (byte)'9')
            {
                return false;
            }

            parsed = parsed * 10 + (c - (byte)'0');
            if (parsed > byte.MaxValue)
            {
                return false;
            }
        }

        value = (byte)parsed;
        return true;
    }

    private static bool TryParseSmallNumber(ReadOnlySpan<byte> token, int max, out int value)
    {
        value = 0;
        if (token.IsEmpty)
        {
            return false;
        }

        int parsed = 0;
        foreach (byte c in token)
        {
            if (c < (byte)'0' || c > (byte)'9')
            {
                return false;
            }

            parsed = parsed * 10 + (c - (byte)'0');
            if (parsed > max)
            {
                return false;
            }
        }

        value = parsed;
        return true;
    }

    private static bool TryParseHexNibble(ReadOnlySpan<byte> token, out int value)
    {
        value = 0;
        if (token.IsEmpty || token.Length > 2)
        {
            return false;
        }

        int parsed = 0;
        foreach (byte c in token)
        {
            int digit = FrameFormat.HexValue(c);
            if (digit < 0)
            {
                return false;
            }

            parsed = (parsed << 4) | digit;
        }

        value = parsed;
        return true;
    }
}
