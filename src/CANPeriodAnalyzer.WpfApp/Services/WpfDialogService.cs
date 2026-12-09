using System.Windows;
using CANPeriodAnalyzer.ViewModels.Services;
using Microsoft.Win32;

namespace CANPeriodAnalyzer.WpfApp.Services;

/// <summary>WPF 的对话框实现，注入给 ViewModel。</summary>
public sealed class WpfDialogService : IDialogService
{
    public string[]? PickLogFiles()
    {
        var dialog = new OpenFileDialog
        {
            Filter = "CAN Log Files (*.asc;*.blf)|*.asc;*.blf|ASC Files (*.asc)|*.asc|BLF Files (*.blf)|*.blf",
            Multiselect = true,
        };

        return dialog.ShowDialog() == true ? dialog.FileNames : null;
    }

    public string? PickCsvSavePath(string suggestedFileName)
    {
        var dialog = new SaveFileDialog
        {
            Filter = "CSV 文件 (*.csv)|*.csv",
            FileName = suggestedFileName,
        };

        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public void ShowInformation(string message, string title = "提示") =>
        MessageBox.Show(Owner, message, title, MessageBoxButton.OK, MessageBoxImage.Information);

    public void ShowWarning(string message, string title = "提示") =>
        MessageBox.Show(Owner, message, title, MessageBoxButton.OK, MessageBoxImage.Warning);

    public void ShowError(string message, string title = "错误") =>
        MessageBox.Show(Owner, message, title, MessageBoxButton.OK, MessageBoxImage.Error);

    public bool Confirm(string message, string title = "确认") =>
        MessageBox.Show(Owner, message, title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    private static Window? Owner => Application.Current?.MainWindow;
}
