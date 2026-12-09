using System.Globalization;

namespace CANPeriodAnalyzer.Core.Columnar;

/// <summary>显示层专用格式化：只在行被真正物化时才产生字符串。</summary>
public static class FrameFormat
{
    private const string HexDigits = "0123456789ABCDEF";

    public static string FormatTimestamp(long micros)
    {
        bool negative = micros < 0;
        long absolute = negative ? -micros : micros;
        long seconds = absolute / 1_000_000;
        long fraction = absolute % 1_000_000;
        string sign = negative ? "-" : string.Empty;
        return sign
            + seconds.ToString(CultureInfo.InvariantCulture)
            + "."
            + fraction.ToString("D6", CultureInfo.InvariantCulture);
    }

    /// <summary>界面列显示格式：0x{ID:X3}（保持旧版 CanFrame.CanIdHex 的呈现）。</summary>
    public static string FormatIdHex(uint id) => "0x" + id.ToString("X3", CultureInfo.InvariantCulture);

    public static string FormatData(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
        {
            return string.Empty;
        }

        Span<char> chars = stackalloc char[data.Length * 3];
        int position = 0;
        for (int i = 0; i < data.Length; i++)
        {
            if (i > 0)
            {
                chars[position++] = ' ';
            }

            byte value = data[i];
            chars[position++] = HexDigits[value >> 4];
            chars[position++] = HexDigits[value & 0x0F];
        }

        return new string(chars[..position]);
    }

    public static int HexValue(byte c) => c switch
    {
        >= (byte)'0' and <= (byte)'9' => c - '0',
        >= (byte)'a' and <= (byte)'f' => c - 'a' + 10,
        >= (byte)'A' and <= (byte)'F' => c - 'A' + 10,
        _ => -1,
    };
}
