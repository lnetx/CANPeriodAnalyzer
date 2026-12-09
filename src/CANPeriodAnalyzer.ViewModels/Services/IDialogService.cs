namespace CANPeriodAnalyzer.ViewModels.Services;

/// <summary>
/// 对话框抽象：ViewModel 不直接引用 MessageBox / OpenFileDialog / SaveFileDialog。
/// </summary>
public interface IDialogService
{
    /// <summary>选择一个或多个日志文件；取消时返回空数组。</summary>
    string[]? PickLogFiles();

    /// <summary>选择 CSV 保存路径；取消时返回 null。</summary>
    string? PickCsvSavePath(string suggestedFileName);

    void ShowInformation(string message, string title = "提示");

    void ShowWarning(string message, string title = "提示");

    void ShowError(string message, string title = "错误");

    /// <summary>是/否确认框。</summary>
    bool Confirm(string message, string title = "确认");
}
