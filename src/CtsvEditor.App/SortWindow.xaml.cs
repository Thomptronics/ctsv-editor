using System.Windows;
using System.Windows.Controls;
using CtsvEditor.Core.Data;

namespace CtsvEditor.App;

/// <summary>Multi-level sort: up to three columns, each ascending or descending, compared as Auto/Text/Number/Date.</summary>
public partial class SortWindow : Window
{
    private readonly (ComboBox Column, ComboBox Order, ComboBox Type)[] _levels;

    public SortWindow(IReadOnlyList<string> columnNames, int initialColumn)
    {
        InitializeComponent();
        _levels = [(Column1, Order1, Type1), (Column2, Order2, Type2), (Column3, Order3, Type3)];

        for (int i = 0; i < _levels.Length; i++)
        {
            var (column, order, type) = _levels[i];
            if (i > 0) column.Items.Add("(none)");
            foreach (var name in columnNames) column.Items.Add(name);
            column.SelectedIndex = i == 0 ? Math.Clamp(initialColumn, 0, columnNames.Count - 1) : 0;
            order.Items.Add("Ascending (A→Z, 0→9)");
            order.Items.Add("Descending (Z→A, 9→0)");
            order.SelectedIndex = 0;
            foreach (var t in Enum.GetNames<SortType>()) type.Items.Add(t);
            type.SelectedIndex = 0;
        }
    }

    public List<SortLevel> Result { get; } = [];

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        Result.Clear();
        for (int i = 0; i < _levels.Length; i++)
        {
            var (column, order, type) = _levels[i];
            int col = i == 0 ? column.SelectedIndex : column.SelectedIndex - 1;
            if (col < 0) continue;
            if (Result.Any(l => l.Column == col)) continue;   // a column repeated later adds nothing
            Result.Add(new SortLevel(col, order.SelectedIndex == 1, (SortType)type.SelectedIndex));
        }
        DialogResult = Result.Count > 0;
    }
}
