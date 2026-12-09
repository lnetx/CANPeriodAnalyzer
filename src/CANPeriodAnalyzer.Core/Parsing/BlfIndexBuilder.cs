using System.Reflection;
using System.Runtime.InteropServices;
using CANPeriodAnalyzer.Core.Columnar;

namespace CANPeriodAnalyzer.Core.Parsing;

/// <summary>一个 BLF 对象解码后的标量元信息（payload 单独放在暂存区）。</summary>
internal struct DecodedFrame
{
    public int Length;
    public ushort Channel;
    public uint Id;
    public CanFrameFlags Flags;
}

/// <summary>
/// Vector BLF（binlog.dll）列式构建器：直接写入列，不产生每帧对象。
/// 兼容 Vector CAN_MESSAGE(1)/CAN_MESSAGE2(86)/CAN_FD_MESSAGE(100)
/// 与周立功 CAN_FD_MESSAGE_64(101)。
/// </summary>
internal static class BlfIndexBuilder
{
    private const uint GenericRead = 0x80000000;
    private const uint ObjTypeCanMessage = 1;
    private const uint ObjTypeCanMessage2 = 86;
    private const uint ObjTypeCanFdMessage = 100;
    private const uint ObjTypeCanFdMessage64 = 101;

    /// <summary>所有 BLF 对象的时间戳统一位于 +24（8 字节纳秒）。</summary>
    private const int TimestampOffset = 24;

    private const int ClassicChannelOffset = 32;
    private const int ClassicFlagsOffset = 34;
    private const int ClassicDlcOffset = 35;
    private const int ClassicIdOffset = 36;
    private const int ClassicDataOffset = 40;
    private const int ClassicMaxPayload = 8;

    private const int FdChannelOffset = 32;
    private const int FdFlagsOffset = 34;
    private const int FdValidLengthOffset = 36;
    private const int FdIdOffset = 40;

    /// <summary>CAN_FD_MESSAGE(100) 的 payload 起始偏移。</summary>
    private const int FdDataOffset = 64;

    private const int Fd64ChannelOffset = 32;
    private const int Fd64ValidLengthOffset = 34;
    private const int Fd64IdOffset = 36;

    /// <summary>CAN_FD_MESSAGE_64(101) 的 payload 起始偏移。</summary>
    private const int Fd64DataOffset = 80;

    private const int MaxPayload = 64;

    private static readonly object ResolverLock = new();
    private static bool _resolverRegistered;

    public static void AppendTo(
        string filePath,
        ColumnWriter writer,
        int fileIndex,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(filePath);

        EnsureResolvers();

        string fullPath = Path.GetFullPath(filePath);

        IntPtr handle = BLCreateFile(fullPath, GenericRead);
        if (handle == IntPtr.Zero)
        {
            throw new IOException($"无法打开 BLF 文件：{Path.GetFileName(filePath)}（请检查路径与 binlog.dll）");
        }

        int bufferSize = 131_072;
        IntPtr buffer = Marshal.AllocHGlobal(bufferSize);
        bool active = false;

        try
        {
            var header = new VBLObjectHeaderBase();
            Span<byte> payload = stackalloc byte[MaxPayload];

            while (BLPeekObject(handle, ref header))
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (header.mObjectSize > bufferSize)
                {
                    if (active)
                    {
                        BLFreeObject(handle, buffer);
                        active = false;
                    }

                    Marshal.FreeHGlobal(buffer);
                    bufferSize = (int)header.mObjectSize + 4096;
                    buffer = Marshal.AllocHGlobal(bufferSize);
                }

                Marshal.StructureToPtr(header, buffer, false);

                if (!BLReadObjectSecure(handle, buffer, header.mObjectSize))
                {
                    continue;
                }

                active = true;
                int objectSize = (int)Math.Min(header.mObjectSize, int.MaxValue);
                int written;

                try
                {
                    written = DecodeObject(buffer, objectSize, header.mObjectType, payload, out DecodedFrame frame);
                    if (written < 0)
                    {
                        continue;
                    }

                    ulong timestampNs = unchecked((ulong)Marshal.ReadInt64(buffer, TimestampOffset));
                    long timestampUs = (long)(timestampNs / 1000UL);

                    writer.Append(
                        timestampUs,
                        frame.Id,
                        (byte)Math.Min(frame.Channel, byte.MaxValue),
                        (byte)frame.Length,
                        (byte)frame.Flags,
                        fileIndex);

                    if (frame.Length > 8)
                    {
                        writer.AppendPayload(payload[..8], payload.Slice(8, frame.Length - 8));
                    }
                    else
                    {
                        writer.AppendPayload(payload[..frame.Length]);
                    }
                }
                finally
                {
                    if (active)
                    {
                        BLFreeObject(handle, buffer);
                        active = false;
                    }
                }

                // binlog.dll 不暴露当前读取位置，无法给出可信的字节进度；
                // 界面用「不确定进度」展示 BLF 分析，这里只在结束时报告完成。
            }
        }
        finally
        {
            if (active)
            {
                BLFreeObject(handle, buffer);
            }

            Marshal.FreeHGlobal(buffer);
            BLCloseHandle(handle);
        }

        progress?.Report(1d);
    }

    /// <summary>
    /// 解码一个 BLF 对象。payload 写入 scratch，标量写入 frame。
    /// 非 CAN 对象返回 -1（调用方跳过）。
    /// </summary>
    private static int DecodeObject(
        IntPtr buffer,
        int objectSize,
        uint objectType,
        Span<byte> scratch,
        out DecodedFrame frame)
    {
        frame = default;

        switch (objectType)
        {
            case ObjTypeCanMessage:
            case ObjTypeCanMessage2:
            {
                if (objectSize < ClassicDataOffset)
                {
                    return -1;
                }

                ushort channel = (ushort)Marshal.ReadInt16(buffer, ClassicChannelOffset);
                byte dirFlags = Marshal.ReadByte(buffer, ClassicFlagsOffset);
                byte dlc = Marshal.ReadByte(buffer, ClassicDlcOffset);
                uint rawId = unchecked((uint)Marshal.ReadInt32(buffer, ClassicIdOffset));

                int length = Math.Clamp((int)dlc, 0, ClassicMaxPayload);
                int available = Math.Max(0, Math.Min(length, objectSize - ClassicDataOffset));
                CopyFromNative(buffer + ClassicDataOffset, scratch[..available]);
                length = available;

                CanFrameFlags flags = CanFrameFlags.None;
                if ((dirFlags & 0x01) != 0)
                {
                    flags |= CanFrameFlags.Tx;
                }

                if ((rawId & 0x8000_0000) != 0)
                {
                    flags |= CanFrameFlags.Extended;
                }

                frame = new DecodedFrame
                {
                    Length = length,
                    Channel = channel,
                    Id = rawId & 0x1FFF_FFFF,
                    Flags = flags,
                };
                return length;
            }

            case ObjTypeCanFdMessage:
            {
                if (objectSize < FdDataOffset)
                {
                    return -1;
                }

                ushort channel = (ushort)Marshal.ReadInt16(buffer, FdChannelOffset);
                byte dirFlags = Marshal.ReadByte(buffer, FdFlagsOffset);
                byte validLength = Marshal.ReadByte(buffer, FdValidLengthOffset);
                uint rawId = unchecked((uint)Marshal.ReadInt32(buffer, FdIdOffset));

                int length = Math.Clamp((int)validLength, 0, MaxPayload);
                int available = Math.Max(0, Math.Min(length, objectSize - FdDataOffset));
                CopyFromNative(buffer + FdDataOffset, scratch[..available]);
                length = available;

                CanFrameFlags flags = CanFrameFlags.Fd;
                if ((dirFlags & 0x01) != 0)
                {
                    flags |= CanFrameFlags.Tx;
                }

                if ((rawId & 0x8000_0000) != 0)
                {
                    flags |= CanFrameFlags.Extended;
                }

                frame = new DecodedFrame
                {
                    Length = length,
                    Channel = channel,
                    Id = rawId & 0x1FFF_FFFF,
                    Flags = flags,
                };
                return length;
            }

            case ObjTypeCanFdMessage64:
            {
                if (objectSize < Fd64DataOffset)
                {
                    return -1;
                }

                byte channel = Marshal.ReadByte(buffer, Fd64ChannelOffset);
                byte validLength = Marshal.ReadByte(buffer, Fd64ValidLengthOffset);
                uint rawId = unchecked((uint)Marshal.ReadInt32(buffer, Fd64IdOffset));

                int length = Math.Clamp((int)validLength, 0, MaxPayload);
                int available = Math.Max(0, Math.Min(length, objectSize - Fd64DataOffset));
                CopyFromNative(buffer + Fd64DataOffset, scratch[..available]);
                length = available;

                // 该厂商布局未暴露方向位，按 Rx 处理
                CanFrameFlags flags = CanFrameFlags.Fd;
                if ((rawId & 0x8000_0000) != 0)
                {
                    flags |= CanFrameFlags.Extended;
                }

                frame = new DecodedFrame
                {
                    Length = length,
                    Channel = channel,
                    Id = rawId & 0x1FFF_FFFF,
                    Flags = flags,
                };
                return length;
            }

            default:
                return -1;
        }
    }

    /// <summary>把非托管内存的 n 个字节复制到 Span（Marshal.Copy 没有 Span 重载）。</summary>
    private static void CopyFromNative(IntPtr source, Span<byte> destination)
    {
        if (destination.IsEmpty)
        {
            return;
        }

        byte[] buffer = new byte[destination.Length];
        Marshal.Copy(source, buffer, 0, destination.Length);
        buffer.CopyTo(destination);
    }

    private static void EnsureResolvers()
    {
        if (_resolverRegistered)
        {
            return;
        }

        lock (ResolverLock)
        {
            if (_resolverRegistered)
            {
                return;
            }

            NativeLibrary.SetDllImportResolver(typeof(BlfIndexBuilder).Assembly, ResolveNativeLibrary);
            _resolverRegistered = true;
        }
    }

    private static IntPtr ResolveNativeLibrary(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!libraryName.Equals("binlog.dll", StringComparison.OrdinalIgnoreCase))
        {
            return IntPtr.Zero;
        }

        string arch = Environment.Is64BitProcess ? "x64" : "x86";

        // 普通 build：dll 复制到输出目录；单文件发布：Content 解压到 extraction 目录，
        // AppContext.BaseDirectory 与 ProcessPath 目录在两种模式下都需要尝试。
        var directories = new List<string> { AppContext.BaseDirectory };
        string? processDirectory = Path.GetDirectoryName(Environment.ProcessPath);
        if (!string.IsNullOrEmpty(processDirectory))
        {
            directories.Add(processDirectory);
        }

        foreach (string directory in directories.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string[] candidates =
            [
                Path.Combine(directory, "NativeLibs", arch, "binlog.dll"),
                Path.Combine(directory, "binlog.dll"),
            ];

            foreach (string candidate in candidates)
            {
                if (File.Exists(candidate))
                {
                    return NativeLibrary.Load(candidate);
                }
            }
        }

        return IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct VBLObjectHeaderBase
    {
        public uint mSignature;
        public ushort mHeaderSize;
        public ushort mHeaderVersion;
        public uint mObjectSize;
        public uint mObjectType;
    }

    [DllImport("binlog.dll", CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    private static extern IntPtr BLCreateFile(string fileName, uint desiredAccess);

    [DllImport("binlog.dll", CallingConvention = CallingConvention.StdCall)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BLCloseHandle(IntPtr handle);

    [DllImport("binlog.dll", CallingConvention = CallingConvention.StdCall)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BLPeekObject(IntPtr handle, ref VBLObjectHeaderBase header);

    [DllImport("binlog.dll", CallingConvention = CallingConvention.StdCall)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BLReadObjectSecure(IntPtr handle, IntPtr buffer, uint size);

    [DllImport("binlog.dll", CallingConvention = CallingConvention.StdCall)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BLFreeObject(IntPtr handle, IntPtr buffer);
}
