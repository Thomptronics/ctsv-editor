using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CtsvEditor.Core;
using CtsvEditor.Core.Data;
using CtsvEditor.Core.Editing;

namespace CtsvEditor.App;

/// <summary>Phase 3: find and replace, Go To, sort, filters and selection stats.</summary>
public partial class MainWindow : IFindHost
{
    private static readonly Dictionary<int, ColumnFilter> s_noFilters = [];

    /// <summary>Filters on the shown tab's columns.</summary>
    private Dictionary<int, ColumnFilter> Filters => _vm.SelectedTab?.Filters ?? s_noFilters;

    /// <summary>Rows that passed the shown tab's filters when they were last applied (null = no filters).</summary>
    private HashSet<CsvRow>? VisibleRows
    {
        get => _vm.SelectedTab?.VisibleRows;
        set
        {
            if (_vm.SelectedTab is { } tab) tab.VisibleRows = value;
        }
    }
    private FindReplaceWindow? _findWindow;
    private SearchOptions? _lastSearch;
    private CsvTextColumn? _headerMenuColumn;
    private readonly DispatcherTimer _statsTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };

    private const int MaxCellsForStats = 2_000_000;

    private void InitDataFeatures()
    {
        _statsTimer.Tick += (_, _) =>
        {
            _statsTimer.Stop();
            UpdateStats();
        };
        Grid.SelectedCellsChanged += (_, _) =>
        {
            ShowMatchHighlight(false);   // moved off the found cell (Find turns it back on for the next match)
            _statsTimer.Stop();
            _statsTimer.Start();
        };
        Closed += (_, _) => _findWindow?.CloseForGood();
    }

    /// <summary>Called when a different document is shown (another tab, or a file reloaded).</summary>
    private void OnDocumentShown()
    {
        ShowMatchHighlight(false);
        _findWindow?.SetColumns(ColumnDisplayNames());
    }

    private List<string> ColumnDisplayNames()
    {
        if (Doc is not { } doc) return [];
        return Enumerable.Range(0, doc.ColumnCount)
            .Select(i => string.IsNullOrWhiteSpace(doc.TitleRow[i])
                ? ColumnNames.Letter(i)
                : $"{ColumnNames.Letter(i)}: {doc.TitleRow[i]}")
            .ToList();
    }

    private int CurrentColumnIndex() =>
        (Grid.CurrentCell.Column as CsvTextColumn)?.ColumnIndex
        ?? (Grid.SelectedCells.Count > 0 ? (Grid.SelectedCells[0].Column as CsvTextColumn)?.ColumnIndex : null)
        ?? 0;

    private CsvTextColumn? ColumnAt(int index) =>
        Grid.Columns.OfType<CsvTextColumn>().FirstOrDefault(c => c.ColumnIndex == index);

    /// <summary>Moves the cursor to one cell, selects it and scrolls it into view.</summary>
    private void SelectCell(int viewIndex, int column)
    {
        if (_rows is null || viewIndex < 0 || viewIndex >= _rows.Count || ColumnAt(column) is not { } col) return;
        var item = _rows[viewIndex]!;
        Grid.UnselectAllCells();
        Grid.CurrentCell = new DataGridCellInfo(item, col);
        Grid.SelectedCells.Add(Grid.CurrentCell);
        Grid.ScrollIntoView(item, col);
    }

    /// <summary>
    /// Gives keyboard focus to the current cell itself, so typing starts editing it. Focusing the grid alone
    /// leaves typing with nowhere to go until a cell is clicked.
    /// </summary>
    private void FocusCurrentCell()
    {
        Grid.Focus();
        if (Grid.CurrentCell is not { Item: { } item, Column: { } column }) return;
        Grid.UpdateLayout();
        if (Grid.ItemContainerGenerator.ContainerFromItem(item) is not DataGridRow row) return;
        if (column.GetCellContent(row)?.Parent is DataGridCell cell) cell.Focus();
    }

    private void Document_CanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = Doc is { ColumnCount: > 0 } && !_vm.IsLoading;
        e.Handled = true;
    }

    // ----- Find and replace -----

    private void Find_Executed(object sender, ExecutedRoutedEventArgs e) => ShowFind(focusReplace: false);

    private void Replace_Executed(object sender, ExecutedRoutedEventArgs e) => ShowFind(focusReplace: true);

    private void ShowFind(bool focusReplace)
    {
        CommitEdits();
        if (_findWindow is null)
        {
            _findWindow = new FindReplaceWindow(this) { Owner = this };
            _findWindow.SetColumns(ColumnDisplayNames());
        }
        _findWindow.Show(focusReplace, initialText: null);   // keeps the previous search text
    }

    private void FindNextCommand_Executed(object sender, ExecutedRoutedEventArgs e) => FindAgain(backward: false);

    private void FindPreviousCommand_Executed(object sender, ExecutedRoutedEventArgs e) => FindAgain(backward: true);

    private void FindAgain(bool backward)
    {
        var options = _findWindow?.IsVisible == true ? _findWindow.CurrentOptions() : _lastSearch;
        if (options is null)
        {
            ShowFind(focusReplace: false);
            return;
        }
        _vm.StatusMessage = FindNext(options, backward);
    }

    public string FindNext(SearchOptions options, bool backward)
    {
        if (Doc is null || _rows is null) return "";
        CommitEdits();
        ShowMatchHighlight(false);
        _lastSearch = options;
        var matcher = new CellMatcher(options);
        var columns = SearchColumns(options);
        int first = _rows.TitleInline ? 1 : 0;
        int rowCount = _rows.Count - first;
        long total = (long)rowCount * columns.Length;
        if (total == 0) return "Nothing to search.";

        // Start just after (or before) the current cell.
        long start = backward ? total : -1;
        if (Grid.CurrentCell.Item is CsvRow current && !_rows.IsTitle(current) && Grid.CurrentCell.Column is CsvTextColumn cc)
        {
            int view = _rows.IndexOf(current) - first;
            int ci = Array.IndexOf(columns, cc.ColumnIndex);
            if (view >= 0)
                start = (long)view * columns.Length + (ci >= 0 ? ci : backward ? columns.Length : -1);
        }

        try
        {
            using var _ = new WaitCursor();
            for (long step = 1; step <= total; step++)
            {
                long pos = backward ? start - step : start + step;
                bool wrapped = pos < 0 || pos >= total;
                pos = ((pos % total) + total) % total;
                int r = (int)(pos / columns.Length), c = columns[(int)(pos % columns.Length)];
                var row = (CsvRow)_rows[r + first]!;
                if (!matcher.IsMatch(row[c])) continue;
                SelectCell(r + first, c);
                ShowMatchHighlight(true);
                KeepMatchUncovered(row, c);
                string where = $"Found in {RowLabel(r + first)}, column {ColumnNames.Letter(c)}.";
                return wrapped ? $"{where} (Search wrapped around.)" : where;
            }
        }
        catch (RegexMatchTimeoutException)
        {
            return "The regular expression took too long. Try a simpler pattern.";
        }
        return NotFoundMessage();
    }

    // The selection brushes the theme uses for cells: in the focused grid, and while another window (Find) has focus.
    private static readonly object[] s_selectedBackgrounds =
        ["DataGridRowSelectedBackgroundThemeBrush", SystemColors.HighlightBrushKey, SystemColors.InactiveSelectionHighlightBrushKey];

    private static readonly object[] s_selectedForegrounds =
        ["DataGridRowSelectedForegroundThemeBrush", SystemColors.HighlightTextBrushKey, SystemColors.InactiveSelectionHighlightTextBrushKey];

    private bool _matchHighlighted;

    /// <summary>
    /// Shows the selected cell in the match colour instead of the selection colour. Find selects exactly the found
    /// cell, so swapping the grid's selection brushes highlights just that cell, wherever it scrolls to. It ends when
    /// the selection changes.
    /// </summary>
    private void ShowMatchHighlight(bool on)
    {
        if (on == _matchHighlighted) return;
        _matchHighlighted = on;
        foreach (var key in s_selectedBackgrounds) Swap(key, ThemeManager.MatchBackground);
        foreach (var key in s_selectedForegrounds) Swap(key, ThemeManager.MatchForeground);

        void Swap(object key, Brush brush)
        {
            if (on) Grid.Resources[key] = brush;
            else Grid.Resources.Remove(key);
        }
    }

    /// <summary>Moves the Find window aside if it covers the found cell, once the grid has scrolled to it.</summary>
    private void KeepMatchUncovered(CsvRow row, int column)
    {
        if (_findWindow is not { IsVisible: true } find) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (!find.IsVisible || !_matchHighlighted || ColumnAt(column) is not { } col) return;
            if (Grid.ItemContainerGenerator.ContainerFromItem(row) is DataGridRow container
                && col.GetCellContent(container)?.Parent is DataGridCell { IsVisible: true } cell)
                find.MoveClearOf(cell);
        });
    }

    private string NotFoundMessage() =>
        _rows?.IsFiltered == true ? "No matches in the rows shown (some rows are hidden by filters)." : "No matches found.";

    private string RowLabel(int viewIndex) =>
        _rows?.DocIndexOfView(viewIndex) is int d ? $"row {d + 1:N0}" : "the title row";

    private int[] SearchColumns(SearchOptions options) =>
        options.Column is int only && Doc is { } doc && only < doc.ColumnCount
            ? [only]
            : Enumerable.Range(0, Doc?.ColumnCount ?? 0).ToArray();

    /// <summary>All matching (row, column) cells among the data rows shown.</summary>
    private List<(CsvRow Row, int Column)> AllMatches(SearchOptions options)
    {
        var result = new List<(CsvRow, int)>();
        if (_rows is null) return result;
        var matcher = new CellMatcher(options);
        var columns = SearchColumns(options);
        for (int i = _rows.TitleInline ? 1 : 0; i < _rows.Count; i++)
        {
            var row = (CsvRow)_rows[i]!;
            foreach (int c in columns)
                if (matcher.IsMatch(row[c])) result.Add((row, c));
        }
        return result;
    }

    public string Count(SearchOptions options)
    {
        CommitEdits();
        try
        {
            using var _ = new WaitCursor();
            int n = AllMatches(options).Count;
            return n == 0 ? NotFoundMessage() : n == 1 ? "1 matching cell." : $"{n:N0} matching cells.";
        }
        catch (RegexMatchTimeoutException)
        {
            return "The regular expression took too long. Try a simpler pattern.";
        }
    }

    /// <summary>Replaces in the current cell if it matches (every occurrence in that cell), then finds the next match.</summary>
    public string ReplaceCurrent(SearchOptions options, string replacement)
    {
        if (Doc is not { } doc) return "";
        CommitEdits();
        var matcher = new CellMatcher(options);
        if (Grid.CurrentCell.Item is CsvRow row && !_rows!.IsTitle(row) && Grid.CurrentCell.Column is CsvTextColumn col
            && (options.Column is null || options.Column == col.ColumnIndex) && matcher.IsMatch(row[col.ColumnIndex]))
        {
            Execute(EditCellsCommand.Create(doc, "Replace", [(row, col.ColumnIndex, matcher.Replace(row[col.ColumnIndex], replacement))]));
            string next = FindNext(options, backward: false);
            return $"Replaced 1 cell. {next}";
        }
        return FindNext(options, backward: false);
    }

    public string ReplaceAll(SearchOptions options, string replacement)
    {
        if (Doc is not { } doc) return "";
        CommitEdits();
        try
        {
            using var _ = new WaitCursor();
            var matcher = new CellMatcher(options);
            var changes = AllMatches(options).Select(m => (m.Row, m.Column, matcher.Replace(m.Row[m.Column], replacement))).ToList();
            var cmd = EditCellsCommand.Create(doc, changes.Count == 1 ? "Replace" : $"Replace All ({changes.Count:N0})", changes);
            if (cmd is null) return changes.Count == 0 ? NotFoundMessage() : "The matching cells already have that value.";
            Execute(cmd);
            int n = cmd.Edits.Count;
            string hidden = _rows?.IsFiltered == true ? " Rows hidden by filters were not changed." : "";
            return (n == 1 ? "Replaced 1 cell." : $"Replaced {n:N0} cells.") + " You can undo this." + hidden;
        }
        catch (RegexMatchTimeoutException)
        {
            return "The regular expression took too long. Try a simpler pattern.";
        }
    }

    // ----- Go To -----

    private void GoTo_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (Doc is not { } doc || _rows is null) return;
        CommitEdits();
        var prompt = new TextPromptWindow("Go To",
            "Row number (120), column (C or a title), or both (C120, \"120, City\"):", "") { Owner = this };
        if (prompt.ShowDialog() != true) return;

        if (!CellAddress.TryParse(prompt.Value, doc.ColumnCount, doc.TitleRow.Cells, out int? row, out int? column))
        {
            MessageBox.Show(this, $"\"{prompt.Value}\" isn't a row number, column, or cell in this file.", "Go To",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        int col = column ?? CurrentColumnIndex();
        int view;
        if (row is int r)
        {
            if (r > doc.Rows.Count)
            {
                MessageBox.Show(this, $"This file has {doc.Rows.Count:N0} data rows.", "Go To", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            view = _rows.ViewIndexOfDoc(r - 1);
            if (view < 0)
            {
                MessageBox.Show(this, $"Row {r:N0} is hidden by a filter. Clear the filters to see it.", "Go To",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
        }
        else
        {
            view = Grid.CurrentCell.Item is { } item ? _rows.IndexOf(item) : -1;
            if (view < 0) view = _rows.TitleInline && _rows.Count > 1 ? 1 : 0;
        }
        SelectCell(view, col);
        FocusCurrentCell();
    }

    // ----- Sort -----

    private void Sort_Executed(object sender, ExecutedRoutedEventArgs e) => ShowSortDialog(CurrentColumnIndex());

    private void ShowSortDialog(int column)
    {
        if (Doc is null) return;
        CommitEdits();
        var dialog = new SortWindow(ColumnDisplayNames(), column) { Owner = this };
        if (dialog.ShowDialog() == true) SortBy(dialog.Result);
    }

    private void SortBy(IReadOnlyList<SortLevel> levels)
    {
        if (Doc is not { } doc) return;
        CommitEdits();
        SortRowsCommand? cmd;
        using (new WaitCursor()) cmd = SortRowsCommand.Create(doc, levels);
        if (cmd is null)
        {
            _vm.StatusMessage = "The rows are already in that order.";
            return;
        }
        doc.History.Execute(cmd);
        var how = levels.Zip(cmd.ResolvedTypes, (l, t) =>
            $"{ColumnLabel(l.Column)} ({t.ToString().ToLowerInvariant()}, {(l.Descending ? "descending" : "ascending")})");
        _vm.StatusMessage = $"Sorted by {string.Join(", then ", how)}. You can undo this.";
    }

    private string ColumnLabel(int column) =>
        Doc is { } doc && !string.IsNullOrWhiteSpace(doc.TitleRow[column]) ? doc.TitleRow[column] : ColumnNames.Letter(column);

    // ----- Filters -----

    private void Filter_Executed(object sender, ExecutedRoutedEventArgs e) => ShowFilterDialog(CurrentColumnIndex());

    private void ShowFilterDialog(int column)
    {
        if (Doc is null) return;
        CommitEdits();
        Filters.TryGetValue(column, out var existing);
        var dialog = new FilterWindow(column, ColumnDisplayNames()[column], existing) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        if (dialog.Result is { } filter) Filters[column] = filter;
        else Filters.Remove(column);
        ApplyFilters();
    }

    private void ReapplyFilters_CanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = Filters.Count > 0;
        e.Handled = true;
    }

    private void ReapplyFilters_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        CommitEdits();
        ApplyFilters();
    }

    private void ClearFilters_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        CommitEdits();
        Filters.Clear();
        ApplyFilters();
    }

    /// <summary>
    /// Works out which rows pass the filters and shows only those. Rows are checked when filters are applied;
    /// editing a cell afterwards doesn't hide its row until Reapply Filters (Ctrl+Alt+L).
    /// </summary>
    private void ApplyFilters()
    {
        if (Doc is not { } doc) return;
        using (new WaitCursor()) VisibleRows = RowFilter.Apply(doc.Rows, Filters.Values);
        RebuildGrid();
        _vm.StatusMessage = Filters.Count == 0 ? "Filters cleared."
            : $"Filtered by {string.Join("; ", Filters.Values.OrderBy(f => f.Column).Select(f => $"{ColumnLabel(f.Column)} {f.Describe()}"))}.";
    }

    // ----- Column header menu -----

    private void ColumnHeader_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        _headerMenuColumn = (sender as DataGridColumnHeader)?.Column as CsvTextColumn;
        if (_headerMenuColumn is null) e.Handled = true;   // the empty area right of the last column
        else if (sender is FrameworkElement { ContextMenu: { } menu })
            foreach (var item in menu.Items.OfType<MenuItem>().Where(i => "ClearFilter".Equals(i.Tag)))
                item.IsEnabled = Filters.ContainsKey(_headerMenuColumn.ColumnIndex);
    }

    private void HeaderSortAscending_Click(object sender, RoutedEventArgs e)
    {
        if (_headerMenuColumn is { } c) SortBy([new SortLevel(c.ColumnIndex)]);
    }

    private void HeaderSortDescending_Click(object sender, RoutedEventArgs e)
    {
        if (_headerMenuColumn is { } c) SortBy([new SortLevel(c.ColumnIndex, Descending: true)]);
    }

    private void HeaderSort_Click(object sender, RoutedEventArgs e)
    {
        if (_headerMenuColumn is { } c) ShowSortDialog(c.ColumnIndex);
    }

    private void HeaderFilter_Click(object sender, RoutedEventArgs e)
    {
        if (_headerMenuColumn is { } c) ShowFilterDialog(c.ColumnIndex);
    }

    private void HeaderClearFilter_Click(object sender, RoutedEventArgs e)
    {
        if (_headerMenuColumn is { } c && Filters.Remove(c.ColumnIndex)) ApplyFilters();
    }

    private void HeaderRename_Click(object sender, RoutedEventArgs e)
    {
        if (_headerMenuColumn is { } c) RenameTitle(c.ColumnIndex);
    }

    /// <summary>Column header content: the title (or letter), plus a filter mark when the column is filtered.
    /// A <paramref name="placeholder"/> (the letter standing in for a blank title) is dimmed.</summary>
    private object HeaderContent(int column, string text, bool placeholder = false)
    {
        bool filtered = Filters.TryGetValue(column, out var filter);
        if (!filtered && !placeholder) return text;
        var label = new TextBlock { Text = text };
        if (placeholder)
        {
            label.FontWeight = FontWeights.Normal;
            label.SetResourceReference(TextBlock.ForegroundProperty, ThemeKeys.MutedText);
        }
        if (!filtered) return label;
        var panel = new StackPanel { Orientation = Orientation.Horizontal, ToolTip = $"Filter: {filter!.Describe()}" };
        panel.Children.Add(label);
        panel.Children.Add(new TextBlock
        {
            Text = "",   // Segoe MDL2 "Filter"
            FontFamily = new System.Windows.Media.FontFamily("Segoe MDL2 Assets"),
            FontWeight = FontWeights.Normal,
            Margin = new Thickness(6, 2, 0, 0),
        });
        ((TextBlock)panel.Children[1]).SetResourceReference(TextBlock.ForegroundProperty, ThemeKeys.Accent);
        return panel;
    }

    // ----- Selection stats -----

    private void UpdateStats()
    {
        int count = Grid.SelectedCells.Count;
        if (count < 2 || Doc is null)
        {
            _vm.StatsText = "";
            return;
        }
        if (count > MaxCellsForStats)
        {
            _vm.StatsText = $"{count:N0} cells selected";
            return;
        }
        var values = Grid.SelectedCells
            .Where(c => c.Item is CsvRow && c.Column is CsvTextColumn)
            .Select(c => ((CsvRow)c.Item)[((CsvTextColumn)c.Column).ColumnIndex]);
        _vm.StatsText = SelectionStats.Compute(values).Format();
    }

    private sealed class WaitCursor : IDisposable
    {
        private readonly Cursor? _previous = Mouse.OverrideCursor;

        public WaitCursor() => Mouse.OverrideCursor = Cursors.Wait;

        public void Dispose() => Mouse.OverrideCursor = _previous;
    }
}
