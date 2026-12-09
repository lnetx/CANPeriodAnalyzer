using System.Windows;
using CANPeriodAnalyzer.Core.Changelog;

namespace CANPeriodAnalyzer.WpfApp.Views;

/// <summary>版本变更履历弹窗：首次启动或版本升级后展示一次。</summary>
public partial class ChangelogWindow : Window
{
    public ChangelogWindow(ReleaseNote note)
    {
        InitializeComponent();

        Headline = note.Title;
        Summary = note.Summary;
        DisplayVersion = AppInfo.DisplayVersion;
        GroupsHost.ItemsSource = note.Groups;

        DataContext = this;
    }

    /// <summary>版本徽标文本，如 V1.1.0。</summary>
    public string DisplayVersion { get; }

    /// <summary>本次更新的主题标题。</summary>
    public string Headline { get; }

    /// <summary>一句话摘要。</summary>
    public string Summary { get; }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnOpenHelp(object sender, RoutedEventArgs e)
    {
        var help = new HelpWindow { Owner = Owner };
        help.ShowDialog();
    }
}
