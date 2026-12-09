using System.Text;
using CANPeriodAnalyzer.Core.Columnar;
using CANPeriodAnalyzer.Core.Parsing;

namespace CANPeriodAnalyzer.Tests;

/// <summary>测试辅助：把 ASC 文本写到临时文件并构造成列式索引。</summary>
internal sealed class AscFixture : IDisposable
{
    private readonly string _directory;

    public AscFixture(params string[] lines) : this(lines, null)
    {
    }

    public AscFixture(string[] lines, string? header)
    {
        _directory = Path.Combine(Path.GetTempPath(), "canperiod-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);

        var builder = new StringBuilder();
        if (header is not null)
        {
            builder.Append(header.Replace("\n", Environment.NewLine)).Append(Environment.NewLine);
        }

        foreach (string line in lines)
        {
            builder.Append(line).Append(Environment.NewLine);
        }

        FilePath = Path.Combine(_directory, "sample.asc");
        File.WriteAllText(FilePath, builder.ToString(), new UTF8Encoding(false));
    }

    public string FilePath { get; }

    public CanLogIndex Build(PayloadMode mode = PayloadMode.Inline)
    {
        var builder = new LogIndexBuilder(mode);
        builder.AddFile(FilePath, null, CancellationToken.None);
        return builder.Build();
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }
        catch
        {
            // 测试清理失败不影响断言
        }
    }
}
