using System.Windows;
using System.Windows.Controls;
using CtsvEditor.Core.Data;

namespace CtsvEditor.App;

/// <summary>Sets or clears the filter on one column.</summary>
public partial class FilterWindow : Window
{
    private readonly int _column;

    public FilterWindow(int column, string columnName, ColumnFilter? existing)
    {
        InitializeComponent();
        _column = column;
        Heading.Text = $"Filter column {columnName}";
        foreach (var c in Enum.GetValues<FilterCondition>()) Condition.Items.Add(Capitalize(ColumnFilter.ConditionName(c)));
        Condition.SelectedIndex = existing is null ? 0 : (int)existing.Condition;
        ValueBox.Text = existing?.Value ?? "";
        MatchCase.IsChecked = existing?.MatchCase ?? false;
        ClearButton.IsEnabled = existing is not null;
        Loaded += (_, _) =>
        {
            ValueBox.Focus();
            ValueBox.SelectAll();
        };
    }

    /// <summary>The new filter, or null if the user chose Clear Filter.</summary>
    public ColumnFilter? Result { get; private set; }

    private FilterCondition SelectedCondition => (FilterCondition)Condition.SelectedIndex;

    private void Condition_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        bool needsValue = ColumnFilter.NeedsValue(SelectedCondition);
        ValueBox.IsEnabled = needsValue;
        MatchCase.IsEnabled = needsValue;
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (ColumnFilter.NeedsValue(SelectedCondition) && ValueBox.Text.Length == 0)
        {
            MessageBox.Show(this, "Type a value to compare with. To find empty cells, choose \"is empty\".", "Filter",
                MessageBoxButton.OK, MessageBoxImage.Information);
            ValueBox.Focus();
            return;
        }
        Result = new ColumnFilter(_column, SelectedCondition,
            ColumnFilter.NeedsValue(SelectedCondition) ? ValueBox.Text : "", MatchCase.IsChecked == true);
        DialogResult = true;
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        Result = null;
        DialogResult = true;
    }

    private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
