using System.Text.Json;
using System.Text.Json.Serialization;

namespace CANPeriodAnalyzer.Core.Config;

/// <summary>规则持久化形态（纯数据，供 config.json 读写）。</summary>
public sealed class RuleSetting
{
    public bool IsEnabled { get; set; } = true;

    public string CanIdHex { get; set; } = "0x123";

    public double ExpectedPeriodMs { get; set; } = 20.0;

    public double ToleranceMs { get; set; } = 2.0;
}

/// <summary>用户设置：多文件列表 + 规则 + 省内存开关。</summary>
public sealed class UserSettings
{
    public List<string> LastFilePaths { get; set; } = [];

    /// <summary>旧版单文件字段，仅为兼容历史 config.json 保留读取。</summary>
    public string LastFilePath { get; set; } = string.Empty;

    public List<RuleSetting> Rules { get; set; } = [];

    /// <summary>省内存模式：ASC 走 LazyFile（BLF 自动回退 Inline）。</summary>
    public bool MemorySaving { get; set; }

    /// <summary>
    /// 已向用户展示过变更履历的版本号。
    /// 与当前版本不一致（含首次启动的空值）时，启动后弹出一次变更履历。
    /// </summary>
    public string LastSeenVersion { get; set; } = string.Empty;
}

public sealed class ConfigService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    private readonly string _configPath;

    public ConfigService(string? configPath = null)
    {
        _configPath = configPath ?? Path.Combine(ResolveBaseDirectory(), "config.json");
    }

    public string ConfigPath => _configPath;

    /// <summary>
    /// 配置文件应放在 exe 旁边。
    /// 单文件发布时 AppContext.BaseDirectory 指向 %TEMP%\.net\... 解压目录
    /// （用户关闭程序后就可能被清掉），因此必须优先使用 Environment.ProcessPath 所在目录。
    /// </summary>
    private static string ResolveBaseDirectory()
    {
        string? processPath = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(processPath))
        {
            string? directory = Path.GetDirectoryName(processPath);
            if (!string.IsNullOrEmpty(directory))
            {
                return directory;
            }
        }

        return AppContext.BaseDirectory;
    }

    public UserSettings Load()
    {
        try
        {
            if (File.Exists(_configPath))
            {
                string json = File.ReadAllText(_configPath);
                UserSettings? settings = JsonSerializer.Deserialize<UserSettings>(json);
                if (settings is not null)
                {
                    Migrate(settings);
                    return settings;
                }
            }
        }
        catch
        {
            // 读取失败回退默认配置
        }

        return CreateDefault();
    }

    public void Save(UserSettings settings)
    {
        try
        {
            string json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(_configPath, json);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"配置保存失败: {ex.Message}");
        }
    }

    private static void Migrate(UserSettings settings)
    {
        if (settings.LastFilePaths.Count == 0 && !string.IsNullOrWhiteSpace(settings.LastFilePath))
        {
            settings.LastFilePaths.Add(settings.LastFilePath);
        }

        settings.Rules ??= [];
        settings.LastFilePaths ??= [];
    }

    private static UserSettings CreateDefault() => new()
    {
        Rules =
        [
            new RuleSetting { CanIdHex = "0x101", ExpectedPeriodMs = 10, ToleranceMs = 1.0 },
            new RuleSetting { CanIdHex = "0x202", ExpectedPeriodMs = 100, ToleranceMs = 5.0 },
        ],
    };
}
