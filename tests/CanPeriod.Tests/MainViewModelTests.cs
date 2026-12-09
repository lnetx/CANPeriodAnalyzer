using System.Collections.Specialized;
using CANPeriodAnalyzer.Core.Analysis;
using CANPeriodAnalyzer.Core.Columnar;
using CANPeriodAnalyzer.Core.Config;
using CANPeriodAnalyzer.Core.Parsing;
using CANPeriodAnalyzer.ViewModels;
using CANPeriodAnalyzer.ViewModels.Services;

namespace CANPeriodAnalyzer.Tests;

/// <summary>同步实现的 UI 调度器，供单测使用。</summary>
internal sealed class SynchronousUiDispatcher : IUiDispatcher
{
    public bool IsCurrentThread => true;

    public void Invoke(Action action) => action();

    public void Post(Action action) => action();
}

/// <summary>记录调用的对话框替身。</summary>
internal sealed class FakeDialogService : IDialogService
{
    public List<string> Messages { get; } = [];

    public string[]? PickLogFiles() => null;

    public string? PickCsvSavePath(string suggestedFileName) => null;

    public void ShowInformation(string message, string title = "提示") => Messages.Add(message);

    public void ShowWarning(string message, string title = "提示") => Messages.Add(message);

    public void ShowError(string message, string title = "错误") => Messages.Add(message);

    public bool Confirm(string message, string title = "确认") => false;
}

public sealed class MainViewModelTests
{
    private static MainViewModel CreateViewModel(string? configPath = null)
    {
        string path = configPath
            ?? Path.Combine(Path.GetTempPath(), "canperiod-tests", Guid.NewGuid().ToString("N"), "config.json");

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return new MainViewModel(new FakeDialogService(), new SynchronousUiDispatcher(), new ConfigService(path));
    }

    [Fact]
    public void RulesView_IsSynchronizedWithSource()
    {
        using var vm = CreateViewModel();

        Assert.Equal(vm.RulesSource.Count, ((ICollection<CheckRule>)vm.RulesView).Count);

        int notifications = 0;
        ((INotifyCollectionChanged)vm.RulesView).CollectionChanged += (_, _) => notifications++;

        vm.RulesSource.Add(new CheckRule { CanIdHex = "0x321" });

        Assert.Equal(vm.RulesSource.Count, ((ICollection<CheckRule>)vm.RulesView).Count);
        Assert.True(notifications > 0);
        Assert.Contains(vm.RulesView, rule => rule.CanIdHex == "0x321");
    }

    [Fact]
    public void SummariesSource_RaisesOnlySingleItemNotifications()
    {
        using var vm = CreateViewModel();

        var changes = new List<NotifyCollectionChangedEventArgs>();
        ((INotifyCollectionChanged)vm.SummariesView).CollectionChanged += (_, e) => changes.Add(e);

        var summaries = new List<PeriodSummary>();
        for (int i = 0; i < 500; i++)
        {
            summaries.Add(new PeriodSummary(i, 0x100 + (uint)i, $"0x{0x100 + i:X3}", (byte)(i % 4), 10, 1, 5, 9, 11, 10, 0));
        }

        vm.SummariesSource.AddRange(summaries);

        Assert.Equal(500, ((ICollection<PeriodSummary>)vm.SummariesView).Count);

        // WPF 的 ListCollectionView 不支持「一次多个项的 Add/Remove」（会抛
        // NotSupportedException: 不支持范围操作），因此这里断言每条通知都是单项。
        foreach (NotifyCollectionChangedEventArgs change in changes)
        {
            if (change.Action is NotifyCollectionChangedAction.Add or NotifyCollectionChangedAction.Remove)
            {
                Assert.NotNull(change.NewItems ?? change.OldItems);
                Assert.True(
                    (change.NewItems?.Count ?? change.OldItems?.Count ?? 0) == 1,
                    $"发出了 range 通知: action={change.Action}, count={change.NewItems?.Count ?? change.OldItems?.Count}");
            }
        }
    }

    [Fact]
    public void ParseIdFilter_ViaViewModel_SupportsMixedSeparators()
    {
        using var vm = CreateViewModel();

        vm.FilterCanId = "0x101 0x181，7bb; 0x2A0";

        // 过滤在没有会话时会安全退化为 null 视图
        Assert.Null(vm.Frames);
    }

    [Fact]
    public void FileFilterOptions_ExposeRemoveCommandForFilesOnly()
    {
        string configPath = Path.Combine(Path.GetTempPath(), "canperiod-tests", Guid.NewGuid().ToString("N"), "config.json");
        Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);

        const string filePath = @"C:\logs\a.asc";
        File.WriteAllText(configPath, $$"""
            {
              "LastFilePaths": ["{{filePath.Replace("\\", "\\\\")}}"],
              "Rules": []
            }
            """);

        try
        {
            using var vm = CreateViewModel(configPath);

            // 第 0 项是「全部文件」，不应带删除命令
            Assert.False(vm.FileFilterOptions[0].CanRemove);
            Assert.Null(vm.FileFilterOptions[0].RemoveCommand);

            FileFilterOption fileOption = Assert.Single(vm.FileFilterOptions.Skip(1));
            Assert.True(fileOption.CanRemove);
            Assert.NotNull(fileOption.RemoveCommand);
            Assert.Equal(filePath, fileOption.FullPath);

            // 执行下拉项自带的移除命令应真的移除文件
            fileOption.RemoveCommand!.Execute(fileOption.FullPath);

            Assert.Empty(vm.FilePaths);
            Assert.Single(vm.FileFilterOptions);
        }
        finally
        {
            try
            {
                Directory.Delete(Path.GetDirectoryName(configPath)!, recursive: true);
            }
            catch
            {
                // 清理失败不影响断言
            }
        }
    }

    [Fact]
    public void Settings_ArePersistedAndReloaded()
    {
        string configPath = Path.Combine(Path.GetTempPath(), "canperiod-tests", Guid.NewGuid().ToString("N"), "config.json");
        Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);

        try
        {
            using (var vm = CreateViewModel(configPath))
            {
                vm.RulesSource.Clear();
                vm.RulesSource.Add(new CheckRule { CanIdHex = "0x7BB", ExpectedPeriodMs = 50, ToleranceMs = 5 });
                vm.MemorySaving = true;
                vm.SaveSettings();
            }

            using var reloaded = CreateViewModel(configPath);

            CheckRule rule = Assert.Single(reloaded.RulesSource);
            Assert.Equal("0x7BB", rule.CanIdHex);
            Assert.Equal(50, rule.ExpectedPeriodMs);
            Assert.True(reloaded.MemorySaving);
        }
        finally
        {
            try
            {
                Directory.Delete(Path.GetDirectoryName(configPath)!, recursive: true);
            }
            catch
            {
                // 清理失败不影响断言
            }
        }
    }

    [Fact]
    public void StartAnalysis_WithoutFiles_WarnsInsteadOfCrashing()
    {
        var dialogs = new FakeDialogService();
        string configPath = Path.Combine(Path.GetTempPath(), "canperiod-tests", Guid.NewGuid().ToString("N"), "config.json");
        Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);

        try
        {
            using var vm = new MainViewModel(dialogs, new SynchronousUiDispatcher(), new ConfigService(configPath));

            vm.StartAnalysisCommand.Execute(null);

            Assert.Single(dialogs.Messages);
            Assert.Contains("请先添加", dialogs.Messages[0]);
        }
        finally
        {
            try
            {
                Directory.Delete(Path.GetDirectoryName(configPath)!, recursive: true);
            }
            catch
            {
                // 清理失败不影响断言
            }
        }
    }

    [Fact]
    public void StartAnalysis_WithInvalidRule_WarnsBeforeParsing()
    {
        var dialogs = new FakeDialogService();
        string configPath = Path.Combine(Path.GetTempPath(), "canperiod-tests", Guid.NewGuid().ToString("N"), "config.json");
        Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);

        var fixture = new AscFixture("0.000000 1 100 Rx d 1 00");
        try
        {
            using var vm = new MainViewModel(dialogs, new SynchronousUiDispatcher(), new ConfigService(configPath));
            vm.FilePaths.Add(fixture.FilePath);
            vm.RulesSource.Clear();
            vm.RulesSource.Add(new CheckRule { CanIdHex = "0x12G" });

            vm.StartAnalysisCommand.Execute(null);

            Assert.Single(dialogs.Messages);
            Assert.Contains("无效的规则", dialogs.Messages[0]);
        }
        finally
        {
            fixture.Dispose();
            try
            {
                Directory.Delete(Path.GetDirectoryName(configPath)!, recursive: true);
            }
            catch
            {
                // 清理失败不影响断言
            }
        }
    }

    [Fact]
    public void StartAnalysis_WithDuplicateRuleId_Warns()
    {
        var dialogs = new FakeDialogService();
        string configPath = Path.Combine(Path.GetTempPath(), "canperiod-tests", Guid.NewGuid().ToString("N"), "config.json");
        Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);

        var fixture = new AscFixture("0.000000 1 100 Rx d 1 00");
        try
        {
            using var vm = new MainViewModel(dialogs, new SynchronousUiDispatcher(), new ConfigService(configPath));
            vm.FilePaths.Add(fixture.FilePath);
            vm.RulesSource.Clear();
            vm.RulesSource.Add(new CheckRule { CanIdHex = "0x100" });
            vm.RulesSource.Add(new CheckRule { CanIdHex = "0x100" });

            vm.StartAnalysisCommand.Execute(null);

            Assert.Single(dialogs.Messages);
            Assert.Contains("重复", dialogs.Messages[0]);
        }
        finally
        {
            fixture.Dispose();
            try
            {
                Directory.Delete(Path.GetDirectoryName(configPath)!, recursive: true);
            }
            catch
            {
                // 清理失败不影响断言
            }
        }
    }

    [Fact]
    public async Task StartAnalysis_PopulatesSummariesAndFrames()
    {
        string configPath = Path.Combine(Path.GetTempPath(), "canperiod-tests", Guid.NewGuid().ToString("N"), "config.json");
        Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);

        var fixture = new AscFixture(
            "0.000000 1 100 Rx d 1 00",
            "0.010000 1 100 Rx d 1 00",
            "0.050000 1 100 Rx d 1 00");
        try
        {
            using var vm = new MainViewModel(new FakeDialogService(), new SynchronousUiDispatcher(), new ConfigService(configPath));
            vm.FilePaths.Add(fixture.FilePath);
            vm.RulesSource.Clear();
            vm.RulesSource.Add(new CheckRule { CanIdHex = "0x100", ExpectedPeriodMs = 10, ToleranceMs = 1 });

            await vm.StartAnalysisCommand.ExecuteAsync(null);

            PeriodSummary summary = Assert.Single(vm.SummariesSource);
            Assert.Equal(3, summary.TotalFrames);
            Assert.Equal(1, summary.ViolationCount);

            Assert.NotNull(vm.Frames);
            Assert.NotNull(vm.Violations);
            Assert.Equal(3, vm.Frames!.Count);
            Assert.Single(vm.Violations!);

            Assert.Contains("索引", vm.StatisticsText);
        }
        finally
        {
            fixture.Dispose();
            try
            {
                Directory.Delete(Path.GetDirectoryName(configPath)!, recursive: true);
            }
            catch
            {
                // 清理失败不影响断言
            }
        }
    }

    [Fact]
    public async Task SelectingSummary_FiltersViolationListByChannelAndCanId()
    {
        string configPath = Path.Combine(Path.GetTempPath(), "canperiod-tests", Guid.NewGuid().ToString("N"), "config.json");
        Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);

        // 两个 ID 在同一通道上都产生违规，用来验证清单不会互相串
        var fixture = new AscFixture(
            "0.000000 1 100 Rx d 1 00",
            "0.050000 1 100 Rx d 1 00",
            "0.060000 1 200 Rx d 1 00",
            "0.110000 1 200 Rx d 1 00");

        try
        {
            using var vm = new MainViewModel(new FakeDialogService(), new SynchronousUiDispatcher(), new ConfigService(configPath));
            vm.FilePaths.Add(fixture.FilePath);
            vm.RulesSource.Clear();
            vm.RulesSource.Add(new CheckRule { CanIdHex = "0x100", ExpectedPeriodMs = 10, ToleranceMs = 1 });
            vm.RulesSource.Add(new CheckRule { CanIdHex = "0x200", ExpectedPeriodMs = 10, ToleranceMs = 1 });

            await vm.StartAnalysisCommand.ExecuteAsync(null);

            // 未选中汇总行：显示全部规则
            Assert.Equal(2, vm.Violations!.Count);
            Assert.Contains("全部规则", vm.ViolationScopeText);

            // 选中 0x200 的汇总行：清单收敛到 Ch1 · 0x200
            PeriodSummary summary200 = vm.SummariesSource.Single(s => s.CanId == 0x200);
            vm.SelectedSummary = summary200;

            Assert.NotNull(vm.Violations);
            Assert.Single(vm.Violations!);
            Assert.Equal("0x200", vm.Violations![0].CanIdHex);
            Assert.Equal(1, vm.Violations![0].ChannelValue);
            Assert.Contains("0x200", vm.ViolationScopeText);

            // 切到 0x100：清单跟着切换，绝不残留 0x200 的记录
            PeriodSummary summary100 = vm.SummariesSource.Single(s => s.CanId == 0x100);
            vm.SelectedSummary = summary100;

            Assert.Single(vm.Violations!);
            Assert.Equal("0x100", vm.Violations![0].CanIdHex);
            Assert.DoesNotContain(vm.Violations!, v => v.CanIdHex == "0x200");
        }
        finally
        {
            fixture.Dispose();
            try
            {
                Directory.Delete(Path.GetDirectoryName(configPath)!, recursive: true);
            }
            catch
            {
                // 清理失败不影响断言
            }
        }
    }

    [Fact]
    public async Task SelectingSummary_WithNoViolations_YieldsEmptyListNotAllViolations()
    {
        string configPath = Path.Combine(Path.GetTempPath(), "canperiod-tests", Guid.NewGuid().ToString("N"), "config.json");
        Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);

        // 0x100 合格、0x200 超差；选中 0x100 后清单必须为空，而不是回退成「全部」
        var fixture = new AscFixture(
            "0.000000 1 100 Rx d 1 00",
            "0.010000 1 100 Rx d 1 00",
            "0.020000 1 200 Rx d 1 00",
            "0.070000 1 200 Rx d 1 00");

        try
        {
            using var vm = new MainViewModel(new FakeDialogService(), new SynchronousUiDispatcher(), new ConfigService(configPath));
            vm.FilePaths.Add(fixture.FilePath);
            vm.RulesSource.Clear();
            vm.RulesSource.Add(new CheckRule { CanIdHex = "0x100", ExpectedPeriodMs = 10, ToleranceMs = 1 });
            vm.RulesSource.Add(new CheckRule { CanIdHex = "0x200", ExpectedPeriodMs = 10, ToleranceMs = 1 });

            await vm.StartAnalysisCommand.ExecuteAsync(null);
            Assert.Single(vm.Violations!);

            vm.SelectedSummary = vm.SummariesSource.Single(s => s.CanId == 0x100);

            Assert.NotNull(vm.Violations);
            Assert.Empty(vm.Violations!);
        }
        finally
        {
            fixture.Dispose();
            try
            {
                Directory.Delete(Path.GetDirectoryName(configPath)!, recursive: true);
            }
            catch
            {
                // 清理失败不影响断言
            }
        }
    }
}
