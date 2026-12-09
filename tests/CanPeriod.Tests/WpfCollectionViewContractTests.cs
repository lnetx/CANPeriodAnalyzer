using System.Collections.Specialized;
using System.Windows.Data;
using CANPeriodAnalyzer.Core.Analysis;
using CANPeriodAnalyzer.Core.Config;
using CANPeriodAnalyzer.ViewModels;
using CANPeriodAnalyzer.ViewModels.Services;

namespace CANPeriodAnalyzer.Tests;

/// <summary>
/// WPF 集合视图契约回归测试。
///
/// WPF 的 <see cref="ListCollectionView"/> 不支持「一次携带多个项的 Add/Remove」，
/// 会抛 NotSupportedException（中文运行时消息：不支持范围操作）。
/// 这里用真实的 ListCollectionView 包一层，确保 ViewModel 暴露的集合不会踩到它。
/// 该测试必须跑在 STA 线程上。
/// </summary>
public sealed class WpfCollectionViewContractTests
{
    [Fact]
    public void SummariesView_AddRange_DoesNotBreakWpfListCollectionView()
    {
        RunOnStaThread(() =>
        {
            using var vm = new MainViewModel(
                new FakeDialogService(),
                new SynchronousUiDispatcher(),
                new ConfigService(TempConfigPath()));

            var view = new ListCollectionView((System.Collections.IList)vm.SummariesView);

            var summaries = new List<PeriodSummary>();
            for (int i = 0; i < 50; i++)
            {
                summaries.Add(new PeriodSummary(
                    i, 0x100 + (uint)i, $"0x{0x100 + i:X3}", (byte)(i % 4), 10, 1, 5, 9, 11, 10, 0));
            }

            // 触发 AddRange：若发出 range 通知，ListCollectionView 会在这里抛出异常
            vm.SummariesSource.AddRange(summaries);

            Assert.Equal(50, view.Count);
        });
    }

    [Fact]
    public void RulesView_AddRemove_DoesNotBreakWpfListCollectionView()
    {
        RunOnStaThread(() =>
        {
            using var vm = new MainViewModel(
                new FakeDialogService(),
                new SynchronousUiDispatcher(),
                new ConfigService(TempConfigPath()));

            var view = new ListCollectionView((System.Collections.IList)vm.RulesView);

            var rule = new CheckRule { CanIdHex = "0x7BB" };
            vm.RulesSource.Add(rule);

            Assert.Equal(((System.Collections.ICollection)vm.RulesView).Count, view.Count);

            vm.RulesSource.Remove(rule);

            Assert.Equal(((System.Collections.ICollection)vm.RulesView).Count, view.Count);
        });
    }

    [Fact]
    public void SynchronizedViews_ExposeNonGenericIList()
    {
        RunOnStaThread(() =>
        {
            using var vm = new MainViewModel(
                new FakeDialogService(),
                new SynchronousUiDispatcher(),
                new ConfigService(TempConfigPath()));

            // WPF 只有在拿到非泛型 IList 时才会「包装」而不是「枚举复制」。
            Assert.IsAssignableFrom<System.Collections.IList>(vm.RulesView);
            Assert.IsAssignableFrom<System.Collections.IList>(vm.SummariesView);
        });
    }

    private static string TempConfigPath()
    {
        string path = Path.Combine(
            Path.GetTempPath(),
            "canperiod-tests",
            Guid.NewGuid().ToString("N"),
            "config.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return path;
    }

    /// <summary>WPF 集合视图要求 STA 线程。</summary>
    private static void RunOnStaThread(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();

        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "STA 线程执行超时");

        if (failure is not null)
        {
            throw new Xunit.Sdk.XunitException($"STA 线程内断言失败: {failure}");
        }
    }
}
