using System.Windows;
using CANPeriodAnalyzer.Core.Changelog;

namespace CANPeriodAnalyzer.WpfApp.Views;

public partial class HelpWindow : Window
{
    public HelpWindow()
    {
        InitializeComponent();

        DisplayVersion = AppInfo.DisplayVersion;
        Notes = [.. ChangelogCatalog.All.Select(note => new NoteView(note, note.Version == AppInfo.Version))];

        DataContext = this;
    }

    /// <summary>版本徽标，取自程序集版本，避免与弹窗两处硬编码。</summary>
    public string DisplayVersion { get; }

    /// <summary>完整的版本履历（最新在前）。</summary>
    public IReadOnlyList<NoteView> Notes { get; }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>更新日志条目的一行视图。</summary>
    public sealed class NoteView
    {
        public NoteView(ReleaseNote note, bool isCurrent)
        {
            Note = note;
            IsCurrent = isCurrent;
        }

        public ReleaseNote Note { get; }

        public bool IsCurrent { get; }

        public string Header => "V" + Note.Version + " · " + Note.Title;
    }
}
