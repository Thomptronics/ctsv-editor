using System.Windows;
using CtsvEditor.Core;

namespace CtsvEditor.App;

/// <summary>The load-time warning for rows with the wrong number of columns (R2).</summary>
public partial class RaggedRowsWindow : Window
{
    private const int MaxShown = 50;
    private readonly RaggedRowReport _report;

    public RaggedRowsWindow(RaggedRowReport report, string fileName)
    {
        InitializeComponent();
        _report = report;

        HeadingText.Text = $"Some rows in \"{fileName}\" have a different number of columns.";
        SummaryText.Text = report.Summary;

        foreach (var entry in report.Entries.Take(MaxShown)) RowList.Items.Add(report.Describe(entry));
        int hidden = report.Entries.Count - MaxShown;
        MoreText.Text = hidden > 0 ? $"…and {hidden:N0} more. Use Copy Full List to see them all." : "";
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(_report.FullText());
            CopyButton.Content = "Copied";
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            MessageBox.Show(this, "The clipboard is in use by another program. Please try again.", "Copy");
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e) => Close();
}
