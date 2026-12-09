using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using CANPeriodAnalyzer.Core.Analysis;
using CANPeriodAnalyzer.Core.Columnar;
using CANPeriodAnalyzer.Core.Config;
using CANPeriodAnalyzer.Core.Export;
using CANPeriodAnalyzer.Core.Parsing;
using CANPeriodAnalyzer.Core.Query;
using CANPeriodAnalyzer.Core.Session;
using CANPeriodAnalyzer.ViewModels.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ObservableCollections;

namespace CANPeriodAnalyzer.ViewModels;

/// <summary>文件过滤下拉项。</summary>
public sealed class FileFilterOption
{
    public string DisplayText { get; init; } = string.Empty;

    public string FullPath { get; init; } = string.Empty;

    public bool IsAllItem { get; init; }

    public int FileIndex { get; init; }

    /// <summary>「全部文件」项没有移除命令；下拉项模板直接绑定它，避免跨 Popup 找祖先。</summary>
    public System.Windows.Input.ICommand? RemoveCommand { get; init; }

    public bool CanRemove => RemoveCommand is not null;
}

/// <summary>
/// 主界面 ViewModel：不引用任何 System.Windows 类型。
/// 规则表与汇总表用 ObservableCollections 同步视图；违规清单与原始帧用虚拟 IList。
/// </summary>
public partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly IDialogService _dialogs;
    private readonly IUiDispatcher _ui;
    private readonly ConfigService _config;

    private LogSession? _session;
    private IReadOnlyList<PeriodRule> _activeRules = [];
    private bool _disposed;

    // ---- 小表：ObservableCollections（合批通知 + 线程安全同步视图）----
    public ObservableList<CheckRule> RulesSource { get; } = new();

    public ObservableList<PeriodSummary> SummariesSource { get; } = new();

    public INotifyCollectionChangedSynchronizedViewList<CheckRule> RulesView { get; }

    public INotifyCollectionChangedSynchronizedViewList<PeriodSummary> SummariesView { get; }

    // ---- 多文件 ----
    public ObservableCollection<string> FilePaths { get; } = new();

    public ObservableCollection<FileFilterOption> FileFilterOptions { get; } = new();

    // ---- 大表：虚拟 IList ----
    [ObservableProperty]
    private FrameVirtualList? _frames;

    [ObservableProperty]
    private ViolationVirtualList? _violations;

    [ObservableProperty]
    private CanFrameRow? _selectedFrame;

    [ObservableProperty]
    private ViolationRow? _selectedViolation;

    [ObservableProperty]
    private PeriodSummary? _selectedSummary;

    [ObservableProperty]
    private int _selectedFrameIndex = -1;

    [ObservableProperty]
    private int _sourceFileFilter;

    [ObservableProperty]
    private string _filterCanId = string.Empty;

    [ObservableProperty]
    private string _statusText = "就绪";

    [ObservableProperty]
    private double _progressValue;

    [ObservableProperty]
    private bool _isProgressIndeterminate;

    [ObservableProperty]
    private bool _isAnalyzing;

    [ObservableProperty]
    private bool _memorySaving;

    [ObservableProperty]
    private string _statisticsText = string.Empty;

    /// <summary>违规清单当前的作用域提示（全部规则 / Ch2 · 0x617 · N 条）。</summary>
    [ObservableProperty]
    private string _violationScopeText = "全部规则";

    public MainViewModel(
        IDialogService dialogs,
        IUiDispatcher uiDispatcher,
        ConfigService? configService = null)
    {
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _ui = uiDispatcher ?? throw new ArgumentNullException(nameof(uiDispatcher));
        _config = configService ?? new ConfigService();

        if (!_ui.IsCurrentThread)
        {
            throw new InvalidOperationException(
                "MainViewModel 必须在 UI 线程构造：ObservableCollections 的同步视图依赖创建线程。");
        }

        // ObservableCollections 的同步视图必须在 UI 线程创建。
        //
        // 这里必须用 CreateView().ToNotifyCollectionChanged()（逐项通知），
        // 不能用 ToNotifyCollectionChangedSlim()：Slim 会把 AddRange 发成
        // 「一次携带多个项的 Add」，而 WPF 的 ListCollectionView 明确拒绝这种
        // range 通知，会抛 NotSupportedException("不支持范围操作")。
        RulesView = RulesSource.CreateView(x => x).ToNotifyCollectionChanged();
        SummariesView = SummariesSource.CreateView(x => x).ToNotifyCollectionChanged();

        LoadSettings();
    }

    public IReadOnlyList<uint> EffectiveRuleIds
    {
        get
        {
            var ids = new List<uint>();
            foreach (CheckRule rule in RulesSource)
            {
                if (rule.IsEnabled && rule.TryGetCanId(out uint id))
                {
                    ids.Add(id);
                }
            }

            return ids;
        }
    }

    private void LoadSettings()
    {
        UserSettings settings = _config.Load();

        MemorySaving = settings.MemorySaving;

        FilePaths.Clear();
        foreach (string path in settings.LastFilePaths)
        {
            if (!string.IsNullOrWhiteSpace(path))
            {
                FilePaths.Add(path);
            }
        }

        RebuildFileFilterOptions();

        RulesSource.Clear();
        foreach (RuleSetting setting in settings.Rules)
        {
            RulesSource.Add(new CheckRule
            {
                CanIdHex = setting.CanIdHex,
                ExpectedPeriodMs = setting.ExpectedPeriodMs,
                ToleranceMs = setting.ToleranceMs,
                IsEnabled = setting.IsEnabled,
            });
        }

        // 仅在版本变化（含首次启动）时提示一次变更履历
        _lastSeenVersion = settings.LastSeenVersion ?? string.Empty;
        _pendingChangelog = !string.Equals(
            _lastSeenVersion,
            Core.Changelog.AppInfo.Version,
            StringComparison.OrdinalIgnoreCase);
    }

    private bool _pendingChangelog;

    /// <summary>已落盘的「已展示版本」，随 SaveSettings 一起写回，避免被新对象覆盖丢失。</summary>
    private string _lastSeenVersion = string.Empty;

    /// <summary>是否存在待展示的变更履历（首次启动或版本升级后为 true）。</summary>
    public bool HasPendingChangelog => _pendingChangelog;

    /// <summary>把当前版本记为「已展示」，避免下次启动重复弹窗。</summary>
    public void MarkChangelogShown()
    {
        _pendingChangelog = false;
        _lastSeenVersion = Core.Changelog.AppInfo.Version;
    }

    public string DisplayVersion => Core.Changelog.AppInfo.DisplayVersion;

    public void SaveSettings()
    {
        var settings = new UserSettings
        {
            MemorySaving = MemorySaving,
            LastFilePaths = [.. FilePaths],
            LastSeenVersion = _lastSeenVersion,
            Rules = [.. RulesSource.Select(r => new RuleSetting
            {
                IsEnabled = r.IsEnabled,
                CanIdHex = r.CanIdHexNormalized,
                ExpectedPeriodMs = r.ExpectedPeriodMs,
                ToleranceMs = r.ToleranceMs,
            })],
        };

        _config.Save(settings);
    }

    // ==================== 文件管理 ====================

    [RelayCommand]
    private void AddFiles()
    {
        string[]? picked = _dialogs.PickLogFiles();
        if (picked is null)
        {
            return;
        }

        foreach (string file in picked)
        {
            if (!FilePaths.Contains(file, StringComparer.OrdinalIgnoreCase))
            {
                FilePaths.Add(file);
            }
        }

        RebuildFileFilterOptions();
        SaveSettings();
    }

    [RelayCommand]
    private void RemoveFile(string? filePath)
    {
        if (string.IsNullOrEmpty(filePath))
        {
            return;
        }

        FilePaths.Remove(filePath);
        RebuildFileFilterOptions();
        InvalidateResults("文件已变更，请点击「开始分析」重新生成结果");
        SaveSettings();
    }

    private void RebuildFileFilterOptions()
    {
        FileFilterOptions.Clear();
        FileFilterOptions.Add(new FileFilterOption { DisplayText = "📁 全部文件", IsAllItem = true, FileIndex = -1 });

        for (int i = 0; i < FilePaths.Count; i++)
        {
            FileFilterOptions.Add(new FileFilterOption
            {
                DisplayText = Path.GetFileName(FilePaths[i]),
                FullPath = FilePaths[i],
                FileIndex = i,
                RemoveCommand = RemoveFileCommand,
            });
        }

        SourceFileFilter = 0;
    }

    private void InvalidateResults(string message)
    {
        ReleaseSession();

        SummariesSource.Clear();
        Frames = null;
        Violations = null;
        SelectedSummary = null;
        SelectedViolation = null;
        SelectedFrame = null;
        SelectedFrameIndex = -1;
        StatisticsText = string.Empty;
        ViolationScopeText = "全部规则";
        StatusText = message;
    }

    // ==================== 规则管理 ====================

    [RelayCommand]
    private void AddRule()
    {
        var rule = new CheckRule { CanIdHex = "0x000", ExpectedPeriodMs = 20, ToleranceMs = 2 };
        RulesSource.Add(rule);
        SaveSettings();
    }

    [RelayCommand]
    private void RemoveRule(CheckRule? rule)
    {
        if (rule is null)
        {
            return;
        }

        RulesSource.Remove(rule);
        SaveSettings();
    }

    // ==================== 分析 ====================

    [RelayCommand]
    private async Task StartAnalysisAsync()
    {
        if (FilePaths.Count == 0)
        {
            _dialogs.ShowWarning("请先添加至少一个 Trace 文件！");
            return;
        }

        foreach (string path in FilePaths)
        {
            if (!File.Exists(path))
            {
                _dialogs.ShowWarning($"文件不存在：{path}");
                return;
            }
        }

        var invalidRules = RulesSource.Where(r => r.IsEnabled && !r.IsValid).ToList();
        if (invalidRules.Count > 0)
        {
            _dialogs.ShowWarning("存在无效的规则（CAN ID 无法解析或周期/容差为负），请修正后再分析。");
            return;
        }

        var duplicate = RulesSource
            .Where(r => r.IsEnabled && r.TryGetCanId(out _))
            .GroupBy(r => r.CanIdHexNormalized, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(g => g.Count() > 1);

        if (duplicate is not null)
        {
            _dialogs.ShowWarning($"CAN ID {duplicate.Key} 存在多条启用规则，请先合并或删除重复项。");
            return;
        }

        IsAnalyzing = true;
        ProgressValue = 0;
        InvalidateResults("分析中...");
        SaveSettings();

        IReadOnlyList<string> files = [.. FilePaths];
        List<CheckRule> ruleSnapshots = [.. RulesSource];

        // BLF 无法通过 binlog.dll 拿到读取位置，只能显示不确定进度：
        // 这里提前定好模式，避免分析途中从「流光」切换成「百分比」造成视觉跳动。
        IsProgressIndeterminate = files.Any(IsBlfFile);

        // 关键：Progress<T> 必须在 UI 线程创建，回调才会回到 UI 线程。
        // 若在 Task.Run 内部创建，同步上下文为空，回调会落到线程池，
        // 导致跨线程 PropertyChanged，进度条就会一顿一顿地刷新。
        var progress = new Progress<double>(fraction =>
        {
            ProgressValue = Math.Clamp(fraction * 100, 0, 100);
        });

        try
        {
            var result = await Task.Run(() => Analyze(files, ruleSnapshots, progress));

            _activeRules = result.Rules;
            _session = new LogSession(result.Index, result.Analysis, result.Rules);

            SummariesSource.Clear();
            SummariesSource.AddRange(result.Analysis.Summaries);

            ApplyFrameFilter();
            ApplyViolationFilter();

            StatisticsText = BuildStatistics(result.Index);
            StatusText = $"分析就绪 | 文件数: {files.Count} | 总帧数: {result.Index.Count:N0} | 违规总数: {result.Analysis.TotalViolations:N0}";
        }
        catch (Exception ex)
        {
            StatusText = "分析中断";
            _dialogs.ShowError($"分析失败: {DescribeException(ex)}");
            InvalidateResults("分析失败");
        }
        finally
        {
            IsAnalyzing = false;
            IsProgressIndeterminate = false;
            ProgressValue = 0;
        }
    }

    private static bool IsBlfFile(string path) =>
        Path.GetExtension(path).Equals(".blf", StringComparison.OrdinalIgnoreCase);

    private AnalysisRunResult Analyze(
        IReadOnlyList<string> files,
        List<CheckRule> rules,
        IProgress<double> progress)
    {
        PayloadMode requested = MemorySaving ? PayloadMode.LazyFile : PayloadMode.Inline;
        PayloadMode mode = LogIndexBuilder.ResolveMode(files, requested);

        var builder = new LogIndexBuilder(mode);

        // 按文件大小做加权，让多文件分析时进度条是单调递增的，
        // 而不是每个文件都从 0 冲到 100 再跳回 0。
        var sizes = new long[files.Count];
        long totalBytes = 0;
        for (int i = 0; i < files.Count; i++)
        {
            sizes[i] = SafeFileLength(files[i]);
            totalBytes += sizes[i];
        }

        long completedBytes = 0;
        for (int i = 0; i < files.Count; i++)
        {
            int fileIndex = i;
            string fileName = Path.GetFileName(files[fileIndex]);

            // 状态栏也来自后台线程，必须经由 UI 调度器回投
            _ui.Post(() => StatusText = $"[{fileIndex + 1}/{files.Count}] 正在解析 {fileName}...");

            long fileSize = sizes[fileIndex];
            long baseBytes = completedBytes;
            var fileProgress = new DelegateProgress(fraction =>
            {
                double overall = totalBytes == 0
                    ? 1d
                    : Math.Clamp((baseBytes + fraction * fileSize) / totalBytes, 0d, 1d);
                progress.Report(overall);
            });

            builder.AddFile(files[fileIndex], fileProgress, CancellationToken.None);
            completedBytes += fileSize;
        }

        progress.Report(1d);

        CanLogIndex index = builder.Build();

        // 只取「启用且合法」的规则，槽位顺序与界面上启用的规则一致
        List<PeriodRule> activeRules = [.. rules.Where(r => r.IsEnabled && r.IsValid).Select(r => r.ToPeriodRule())];
        PeriodAnalysis analysis = PeriodScanner.Scan(index, activeRules);

        return new AnalysisRunResult(index, analysis, activeRules, mode);
    }

    private static long SafeFileLength(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists ? info.Length : 0;
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>同步转发的进度实现，供后台解析内部使用（UI 调度由外层 Progress&lt;T&gt; 负责）。</summary>
    private sealed class DelegateProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }

    private static string BuildStatistics(CanLogIndex index) =>
        $"索引 {index.IndexBytes / 1048576d:N1} MB（{index.BytesPerFrame:N1} B/帧）";

    /// <summary>把异常展开成「类型: 消息（内部异常）」形式，避免只看到一句泛化提示。</summary>
    private static string DescribeException(Exception exception)
    {
        var parts = new List<string>();
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            parts.Add($"{current.GetType().Name}: {current.Message}");
        }

        return string.Join(" → ", parts);
    }

    // ==================== 过滤与联动 ====================

    partial void OnSourceFileFilterChanged(int value)
    {
        ApplyFrameFilter();
        RefreshViolationsUnlessSuppressed();
    }

    partial void OnFilterCanIdChanged(string value) => ApplyFrameFilter();

    partial void OnSelectedSummaryChanged(PeriodSummary? value)
    {
        if (value is null)
        {
            // 取消选中：违规清单回到「全部规则」（仍受文件过滤约束）
            RefreshViolationsUnlessSuppressed();
            return;
        }

        // 选中汇总行：ID + 通道 + 来源文件联动收敛，保证目标帧一定在视图内
        _filterChannel = value.Channel;
        FilterCanId = value.CanIdHex;
        ApplyFrameFilter();

        // 违规清单同步收敛到该 (规则, 通道)，与旧版「每个汇总行自带违规集合」语义一致
        RefreshViolationsUnlessSuppressed();
    }

    private byte? _filterChannel;

    /// <summary>防止「点选违规行 → 收敛文件过滤 → 重载违规列表」把自己的选中项清掉。</summary>
    private bool _suppressViolationRefresh;

    private void RefreshViolationsUnlessSuppressed()
    {
        if (!_suppressViolationRefresh)
        {
            ApplyViolationFilter();
        }
    }

    private void ApplyFrameFilter()
    {
        if (_session is null)
        {
            Frames = null;
            return;
        }

        var filter = new FrameFilter
        {
            Ids = ParseIdFilter(FilterCanId),
            Channel = _filterChannel,
            SourceFile = SourceFileFilter > 0 ? (byte)(SourceFileFilter - 1) : null,
        };

        int[]? rows = filter.Execute(_session.Index);
        Frames = new FrameVirtualList(_session.Index, rows);
        SelectedFrameIndex = -1;
        SelectedFrame = null;
    }

    /// <summary>
    /// 按「当前选中的汇总行（规则 + 通道）」和「文件下拉」重建违规清单。
    /// 未选中汇总行时展示全部规则；选中后只展示该 (规则, 通道)。
    /// </summary>
    private void ApplyViolationFilter()
    {
        if (_session is null)
        {
            Violations = null;
            ViolationScopeText = "全部规则";
            return;
        }

        PeriodSummary? selected = SelectedSummary;
        int? ruleSlot = selected?.RuleSlot;
        byte? channel = selected?.Channel;
        byte? sourceFile = SourceFileFilter > 0 ? (byte)(SourceFileFilter - 1) : null;

        ViolationStore store = _session.Analysis.Violations;

        // 无任何过滤条件：直接全量视图
        if (ruleSlot is null && sourceFile is null)
        {
            Violations = new ViolationVirtualList(_session.Index, _activeRules, store);
            ViolationScopeText = "全部规则";
            return;
        }

        // 过滤后可能一条都没有，这里必须传空数组而不是 null：
        // ViolationVirtualList 用 null 表示「不过滤」，传 null 会把全量数据放出来。
        var indices = new List<int>();
        for (int i = 0; i < store.Count; i++)
        {
            ViolationEntry entry = store[i];

            if (ruleSlot is int slot && entry.RuleSlot != slot)
            {
                continue;
            }

            if (channel is byte entryChannel && entry.Channel != entryChannel)
            {
                continue;
            }

            if (sourceFile is byte file && entry.SourceFile != file)
            {
                continue;
            }

            indices.Add(i);
        }

        Violations = new ViolationVirtualList(_session.Index, _activeRules, store, [.. indices]);

        ViolationScopeText = selected is null
            ? $"全部规则 · {indices.Count:N0} 条"
            : $"Ch{selected.Channel} · {selected.CanIdHex} · {indices.Count:N0} 条";

        // 新视图是另一个实例，旧行对象的归属已失效；确实不在新视图里才清空选中
        if (SelectedViolation is not null && Violations.IndexOf(SelectedViolation) < 0)
        {
            SelectedViolation = null;
        }
    }

    /// <summary>解析 "0x101 0x181，7bb; 0x2A0" 这类混合语法。</summary>
    private static IReadOnlyCollection<uint>? ParseIdFilter(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var ids = new HashSet<uint>();
        char[] separators = [' ', ',', '，', ';', '|'];
        foreach (string raw in text.Split(separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string token = raw;
            if (token.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                token = token[2..];
            }

            token = token.TrimEnd('x', 'X');
            if (token.Length == 0 || token.Length > 8)
            {
                continue;
            }

            if (uint.TryParse(token, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint id))
            {
                ids.Add(id);
            }
        }

        return ids.Count == 0 ? null : ids;
    }

    /// <summary>
    /// 点选违规行：同步收敛过滤条件，把目标帧在视图中的位置算出来。
    /// 不用 DataGridScrollBehavior 的 UpdateLayout，靠 SelectedIndex 绑定自动滚入视野。
    /// </summary>
    partial void OnSelectedViolationChanged(ViolationRow? value)
    {
        if (value is null || _session is null)
        {
            return;
        }

        // 保证目标行在视图内：文件 + 通道 + ID 三项收敛。
        // 收敛文件过滤会触发违规清单重载，这里屏蔽掉，否则本次选中会被清空。
        int fileIndex = value.RowNumber < _session.Index.Count ? _session.Index.SourceFiles[value.RowNumber] : 0;

        _suppressViolationRefresh = true;
        try
        {
            SourceFileFilter = fileIndex + 1;
        }
        finally
        {
            _suppressViolationRefresh = false;
        }

        _filterChannel = value.ChannelValue;
        FilterCanId = value.CanIdHex;
        ApplyFrameFilter();

        int viewIndex = Frames?.IndexOfRow(value.RowNumber) ?? -1;
        if (viewIndex >= 0)
        {
            SelectedFrameIndex = viewIndex;
            SelectedFrame = Frames![viewIndex];
        }
    }

    [RelayCommand]
    private void OpenHelp()
    {
        ShowHelpRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>由 WPF 侧订阅，打开使用说明窗口。</summary>
    public event EventHandler? ShowHelpRequested;

    // ==================== 导出 ====================

    [RelayCommand]
    private async Task ExportReportAsync()
    {
        if (_session is null || SummariesSource.Count == 0)
        {
            _dialogs.ShowWarning("没有可导出的分析数据！");
            return;
        }

        string suggested = $"CAN周期分析报告_{DateTime.Now:yyyyMMdd_HHmmss}.csv";
        string? path = _dialogs.PickCsvSavePath(suggested);
        if (path is null)
        {
            return;
        }

        try
        {
            await CsvReport.ExportAsync(
                path,
                _session.Index,
                [.. SummariesSource],
                _session.Analysis.Violations,
                _activeRules);

            _dialogs.ShowInformation("报告导出成功！");
        }
        catch (Exception ex)
        {
            _dialogs.ShowError($"导出报告失败: {ex.Message}");
        }
    }

    private void ReleaseSession()
    {
        // 先清空 UI 引用，再释放索引
        Frames = null;
        Violations = null;
        _session?.Dispose();
        _session = null;
        _activeRules = [];
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ReleaseSession();
    }

    private sealed record AnalysisRunResult(
        CanLogIndex Index,
        PeriodAnalysis Analysis,
        IReadOnlyList<PeriodRule> Rules,
        PayloadMode Mode);
}
