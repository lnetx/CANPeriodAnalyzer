using CANPeriodAnalyzer.Core.Changelog;
using CANPeriodAnalyzer.Core.Config;
using CANPeriodAnalyzer.ViewModels;
using CANPeriodAnalyzer.ViewModels.Services;

namespace CANPeriodAnalyzer.Tests;

public sealed class ChangelogTests
{
    [Fact]
    public void AppInfo_ReportsProjectVersion()
    {
        // 版本号来源为 Directory.Build.props 的 Version
        Assert.False(string.IsNullOrWhiteSpace(AppInfo.Version));
        Assert.Matches(@"^\d+\.\d+\.\d+", AppInfo.Version);
        Assert.Equal("V" + AppInfo.Version, AppInfo.DisplayVersion);
    }

    [Fact]
    public void Catalog_HasCurrentVersionFirstAndNonEmptyGroups()
    {
        IReadOnlyList<ReleaseNote> notes = ChangelogCatalog.All;

        Assert.NotEmpty(notes);
        Assert.Equal(AppInfo.Version, notes[0].Version);
        Assert.Same(notes[0], ChangelogCatalog.Current);

        foreach (ReleaseNote note in notes)
        {
            Assert.False(string.IsNullOrWhiteSpace(note.Title));
            Assert.NotEmpty(note.Groups);
            Assert.All(note.Groups, group =>
            {
                Assert.False(string.IsNullOrWhiteSpace(group.Title));
                Assert.NotEmpty(group.Lines);
                Assert.All(group.Lines, line => Assert.False(string.IsNullOrWhiteSpace(line)));
            });
        }
    }

    [Fact]
    public void FirstLaunch_HasPendingChangelog()
    {
        using var vm = CreateViewModel(out _);

        Assert.True(vm.HasPendingChangelog);
    }

    [Fact]
    public void AfterMarkingShown_ChangelogIsPersistedAndNotShownAgain()
    {
        string directory = Path.Combine(Path.GetTempPath(), "canperiod-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string configPath = Path.Combine(directory, "config.json");

        try
        {
            using (var vm = CreateViewModel(configPath))
            {
                Assert.True(vm.HasPendingChangelog);

                vm.MarkChangelogShown();
                Assert.False(vm.HasPendingChangelog);

                vm.SaveSettings();
            }

            // 重新加载：不应再弹
            using var reloaded = CreateViewModel(configPath);
            Assert.False(reloaded.HasPendingChangelog);

            // 且 LastSeenVersion 已落盘
            UserSettings settings = new ConfigService(configPath).Load();
            Assert.Equal(AppInfo.Version, settings.LastSeenVersion);
        }
        finally
        {
            Cleanup(directory);
        }
    }

    [Fact]
    public void OlderSeenVersion_TriggersChangelogAgain()
    {
        string directory = Path.Combine(Path.GetTempPath(), "canperiod-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string configPath = Path.Combine(directory, "config.json");

        try
        {
            File.WriteAllText(configPath, """
                {
                  "LastSeenVersion": "0.9.9",
                  "Rules": [],
                  "LastFilePaths": []
                }
                """);

            using var vm = CreateViewModel(configPath);
            Assert.True(vm.HasPendingChangelog);
        }
        finally
        {
            Cleanup(directory);
        }
    }

    [Fact]
    public void EditingOtherSettings_KeepsLastSeenVersion()
    {
        string directory = Path.Combine(Path.GetTempPath(), "canperiod-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string configPath = Path.Combine(directory, "config.json");

        try
        {
            using (var vm = CreateViewModel(configPath))
            {
                vm.MarkChangelogShown();
                vm.SaveSettings();
            }

            // 模拟再次启动后只改了规则并保存
            using (var vm = CreateViewModel(configPath))
            {
                Assert.False(vm.HasPendingChangelog);
                vm.RulesSource.Add(new CheckRule { CanIdHex = "0x321" });
                vm.SaveSettings();
            }

            UserSettings settings = new ConfigService(configPath).Load();
            Assert.Equal(AppInfo.Version, settings.LastSeenVersion);
            Assert.Contains(settings.Rules, rule => rule.CanIdHex == "0x321");
        }
        finally
        {
            Cleanup(directory);
        }
    }

    [Fact]
    public void ConfigPath_DefaultsNextToExecutable()
    {
        // 单文件发布时 AppContext.BaseDirectory 指向 %TEMP%\.net\... 解压目录，
        // 配置必须写在 exe 旁边，否则关闭程序后设置就丢了。
        var service = new ConfigService();

        Assert.Equal("config.json", Path.GetFileName(service.ConfigPath));

        string? processDirectory = Path.GetDirectoryName(Environment.ProcessPath);
        Assert.NotNull(processDirectory);
        Assert.Equal(processDirectory, Path.GetDirectoryName(service.ConfigPath));
    }

    private static MainViewModel CreateViewModel(out string configPath)
    {
        configPath = TempConfigPath();
        return CreateViewModel(configPath);
    }

    private static MainViewModel CreateViewModel(string configPath) =>
        new(new FakeDialogService(), new SynchronousUiDispatcher(), new ConfigService(configPath));

    private static string TempConfigPath() =>
        Path.Combine(Path.GetTempPath(), "canperiod-tests", Guid.NewGuid().ToString("N"), "config.json");

    private static void Cleanup(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch
        {
            // 清理失败不影响断言
        }
    }
}
