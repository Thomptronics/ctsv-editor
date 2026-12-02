using System.Windows;

namespace CtsvEditor.App;

/// <summary>
/// A warning with a list of items (rows or cells), a Copy Full List button, and either OK alone or
/// a primary action plus Cancel. Used for the inconsistent-rows warning (R2) and the TSV warning (R11).
/// </summary>
public partial class ListMessageWindow : Window
{
    private const int MaxShown = 50;
    private readonly string _fullText;

    /// <param name="cancelText">If set, a Cancel button is shown and the dialog returns false when it's used.</param>
    public ListMessageWindow(string title, string heading, string summary, IReadOnlyList<string> items,
        string primaryText = "OK", string? cancelText = null)
    {
        InitializeComponent();
        Title = title;
        HeadingText.Text = heading;
        SummaryText.Text = summary;
        PrimaryButton.Content = primaryText;
        if (cancelText is not null)
        {
            CancelButton.Content = cancelText;
            CancelButton.Visibility = Visibility.Visible;
        }
        else
        {
            PrimaryButton.IsCancel = true;
        }

        foreach (var item in items.Take(MaxShown)) ItemList.Items.Add(item);
        int hidden = items.Count - MaxShown;
        MoreText.Text = hidden > 0 ? $"…and {hidden:N0} more. Use Copy Full List to see them all." : "";
        _fullText = summary + Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, items);
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(_fullText);
            CopyButton.Content = "Copied";
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            MessageBox.Show(this, "The clipboard is in use by another program. Please try again.", "Copy");
        }
    }

    private void Primary_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
