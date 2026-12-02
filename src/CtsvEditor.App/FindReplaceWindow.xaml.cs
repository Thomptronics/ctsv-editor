using System.Windows;
using System.Windows.Controls;
using CtsvEditor.Core.Data;

namespace CtsvEditor.App;

/// <summary>What the Find and Replace window asks the main window to do. Each returns a message to show.</summary>
public interface IFindHost
{
    string FindNext(SearchOptions options, bool backward);
    string Count(SearchOptions options);
    string ReplaceCurrent(SearchOptions options, string replacement);
    string ReplaceAll(SearchOptions options, string replacement);
}

/// <summary>Modeless Find and Replace (Ctrl+F / Ctrl+H). Stays open while you work in the grid.</summary>
public partial class FindReplaceWindow : Window
{
    private readonly IFindHost _host;

    public FindReplaceWindow(IFindHost host)
    {
        InitializeComponent();
        _host = host;
    }

    /// <summary>Fills "Look in" with the document's columns (keeping the choice if still valid).</summary>
    public void SetColumns(IReadOnlyList<string> columnNames)
    {
        int keep = LookIn.SelectedIndex;
        LookIn.Items.Clear();
        LookIn.Items.Add("All columns");
        foreach (var name in columnNames) LookIn.Items.Add(name);
        LookIn.SelectedIndex = keep > 0 && keep < LookIn.Items.Count ? keep : 0;
    }

    public void Show(bool focusReplace, string? initialText)
    {
        if (!string.IsNullOrEmpty(initialText)) FindBox.Text = initialText;
        StatusText.Text = "";
        if (!IsVisible) Show();
        Activate();
        var box = focusReplace ? ReplaceBox : FindBox;
        box.Focus();
        box.SelectAll();
    }

    /// <summary>The current search, or null (with a message shown) if it can't be used.</summary>
    public SearchOptions? CurrentOptions(bool quiet = false)
    {
        var options = new SearchOptions(FindBox.Text, MatchCase.IsChecked == true, WholeCell.IsChecked == true,
            UseRegex.IsChecked == true, LookIn.SelectedIndex > 0 ? LookIn.SelectedIndex - 1 : null);
        try
        {
            _ = new CellMatcher(options);   // validates the text / regular expression
            return options;
        }
        catch (ArgumentException ex)
        {
            if (!quiet) StatusText.Text = ex.Message;
            return null;
        }
    }

    private void Run(Func<SearchOptions, string> action)
    {
        if (CurrentOptions() is { } options) StatusText.Text = action(options);
    }

    private void FindNext_Click(object sender, RoutedEventArgs e) => Run(o => _host.FindNext(o, backward: false));
    private void FindPrevious_Click(object sender, RoutedEventArgs e) => Run(o => _host.FindNext(o, backward: true));
    private void Count_Click(object sender, RoutedEventArgs e) => Run(_host.Count);
    private void Replace_Click(object sender, RoutedEventArgs e) => Run(o => _host.ReplaceCurrent(o, ReplaceBox.Text));
    private void ReplaceAll_Click(object sender, RoutedEventArgs e) => Run(o => _host.ReplaceAll(o, ReplaceBox.Text));
    private void Close_Click(object sender, RoutedEventArgs e) => Hide();

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        // Keep the window (and what was typed) for next time; it is closed with the main window.
        if (Owner is { IsLoaded: true } && !_closingForGood)
        {
            e.Cancel = true;
            Hide();
        }
        base.OnClosing(e);
    }

    private bool _closingForGood;

    public void CloseForGood()
    {
        _closingForGood = true;
        Close();
    }
}
