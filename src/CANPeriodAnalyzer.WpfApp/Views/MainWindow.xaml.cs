using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CANPeriodAnalyzer.ViewModels;

namespace CANPeriodAnalyzer.WpfApp.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        viewModel.ShowHelpRequested += OnShowHelpRequested;
    }

    /// <summary>
    /// 选中项变化时把该行滚入视野。
    /// 原始帧表是虚拟 IList（可能上千万行），DataGrid 只会在逻辑选中后按需创建行容器，
    /// 因此必须显式 ScrollIntoView，否则点选违规记录时列表不会跟过去。
    /// </summary>
    private void OnFramesSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not DataGrid grid || grid.SelectedItem is null)
        {
            return;
        }

        object selected = grid.SelectedItem;

        // 用 Background 优先级：等当前布局/绑定处理完再滚，避免与虚拟化容器生成互相打断
        Dispatcher.BeginInvoke(
            DispatcherPriority.Background,
            new Action(() =>
            {
                if (ReferenceEquals(grid.SelectedItem, selected))
                {
                    grid.ScrollIntoView(selected);
                }
            }));
    }

    private void OnShowHelpRequested(object? sender, EventArgs e)
    {
        var help = new HelpWindow { Owner = this };
        help.ShowDialog();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);

        _viewModel.ShowHelpRequested -= OnShowHelpRequested;
        _viewModel.SaveSettings();
        _viewModel.Dispose();
    }
}
