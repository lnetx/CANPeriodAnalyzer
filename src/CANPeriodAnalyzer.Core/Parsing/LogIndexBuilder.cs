using CANPeriodAnalyzer.Core.Columnar;

namespace CANPeriodAnalyzer.Core.Parsing;

/// <summary>
/// 多文件顺序追加构建器：所有文件拼进同一个列式索引，
/// 通过 SourceFiles 列 + FileRanges 记录分段边界。
/// </summary>
public sealed class LogIndexBuilder
{
    private readonly List<FileRange> _fileRanges = [];
    private readonly List<string> _headerLines = [];
    private readonly ColumnWriter _writer;
    private readonly PayloadMode _requestedMode;
    private PayloadMode _effectiveMode;

    public LogIndexBuilder(PayloadMode mode)
    {
        _requestedMode = mode;
        _effectiveMode = mode;
        _writer = new ColumnWriter(mode);
    }

    /// <summary>实际生效的模式：任一文件是 BLF 时，LazyFile 降级为 Inline。</summary>
    public PayloadMode EffectiveMode => _effectiveMode;

    /// <summary>是否因 BLF 而放弃了 LazyFile。</summary>
    public bool LazyDowngraded => _requestedMode == PayloadMode.LazyFile && _effectiveMode == PayloadMode.Inline;

    public IReadOnlyList<FileRange> FileRanges => _fileRanges;

    public void AddFile(string filePath, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(filePath);

        int fileIndex = _fileRanges.Count;
        int startRow = _writer.RowCount;
        bool isBlf = Path.GetExtension(filePath).Equals(".blf", StringComparison.OrdinalIgnoreCase);

        if (isBlf)
        {
            if (_effectiveMode == PayloadMode.LazyFile)
            {
                throw new InvalidOperationException(
                    "BLF 无法使用 LazyFile 模式：请改用 Inline（PayloadMode.Inline）。");
            }

            BlfIndexBuilder.AppendTo(filePath, _writer, fileIndex, progress, cancellationToken);
        }
        else
        {
            (int frameCount, List<string> headerLines) =
                AschParser.AppendTo(filePath, _writer, fileIndex, progress, cancellationToken);

            _ = frameCount;
            foreach (string header in headerLines)
            {
                _headerLines.Add($"[{Path.GetFileName(filePath)}] {header}");
            }
        }

        int frameCount2 = _writer.RowCount - startRow;
        _fileRanges.Add(new FileRange(fileIndex, filePath, startRow, frameCount2));
    }

    public CanLogIndex Build() => _writer.Build(_fileRanges, _headerLines);

    /// <summary>
    /// 预先判定：混合 ASC + BLF 时若请求 LazyFile，由调用方改为 Inline。
    /// </summary>
    public static PayloadMode ResolveMode(IEnumerable<string> filePaths, PayloadMode requested)
    {
        if (requested != PayloadMode.LazyFile)
        {
            return requested;
        }

        foreach (string path in filePaths)
        {
            if (Path.GetExtension(path).Equals(".blf", StringComparison.OrdinalIgnoreCase))
            {
                return PayloadMode.Inline;
            }
        }

        return PayloadMode.LazyFile;
    }
}
