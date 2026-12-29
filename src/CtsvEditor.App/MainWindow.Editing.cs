using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using CtsvEditor.Core;
using CtsvEditor.Core.Editing;

namespace CtsvEditor.App;

/// <summary>Cell editing, clipboard, clear, delete rows, rename titles, undo/redo (R5–R7, R3a).</summary>
public partial class MainWindow
{
    // ----- History -----

    private void History_Changed(object? sender, HistoryChangedEventArgs e)
    {
        var kind = e.Command.Kind;
        if (kind.HasFlag(EditKind.Columns) && e.Command is IChangesColumns change)
        {
            OnColumnsChanged(change);   // rebuilds the whole grid, rows included
        }
        else if (kind.HasFlag(EditKind.RowOrder) && _rows is not null)
        {
            _rows.Rebuild();
            _vm.VisibleRowCount = _rows.IsFiltered ? _rows.DataCount : null;
            UpdateRowHeaderWidth();
            CollectionViewSource.GetDefaultView(_rows).Refresh();
            SelectRows(e.Command.AffectedRows);
        }
        if (kind.HasFlag(EditKind.Titles)) UpdateColumnHeaders();
        ShowMatchHighlight(false);   // an edit, undo or redo: the cell may no longer match
        _vm.RefreshDocumentState();
        _vm.StatusMessage = "";
    }

    private void Execute(IEditCommand? command)
    {
        if (command is not null && Doc is { } doc) doc.History.Execute(command);
    }

    /// <summary>Finishes any cell being edited, so commands and saves see its new value.</summary>
    private void CommitEdits()
    {
        if (Grid.ItemsSource is null) return;
        Grid.CommitEdit(DataGridEditingUnit.Cell, exitEditingMode: true);
        Grid.CommitEdit(DataGridEditingUnit.Row, exitEditingMode: true);
    }

    private void Undo_CanExecute(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = Doc?.History.CanUndo == true;
    private void Redo_CanExecute(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = Doc?.History.CanRedo == true;

    private void Undo_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        CommitEdits();
        Doc?.History.Undo();
    }

    private void Redo_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        CommitEdits();
        Doc?.History.Redo();
    }

    // ----- Editing a cell in place (R6) -----

    private void Grid_BeginningEdit(object? sender, DataGridBeginningEditEventArgs e)
    {
        if (_dragging || _columnDragging) e.Cancel = true;
    }

    private void Grid_CellEditEnding(object? sender, DataGridCellEditEndingEventArgs e)
    {
        if (e.EditAction != DataGridEditAction.Commit || Doc is not { } doc) return;
        if (e.EditingElement is not TextBox box || e.Column is not CsvTextColumn column || e.Row.Item is not CsvRow row) return;

        string name = ReferenceEquals(row, doc.TitleRow) ? "Rename Column Title" : "Edit Cell";
        Execute(EditCellsCommand.Create(doc, name, [(row, column.ColumnIndex, box.Text)]));
    }

    private void ColumnHeader_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is DataGridColumnHeader { Column: CsvTextColumn column } && _vm.FreezeTopRow)
        {
            RenameTitle(column.ColumnIndex);
            e.Handled = true;
        }
    }

    private void RenameTitle_CanExecute(object sender, CanExecuteRoutedEventArgs e) =>
        e.CanExecute = Doc is not null && TargetColumn() is not null;

    private void RenameTitle_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (TargetColumn() is { } column) RenameTitle(column.ColumnIndex);
    }

    private CsvTextColumn? TargetColumn() =>
        (Grid.CurrentCell.Column ?? (Grid.SelectedCells.Count > 0 ? Grid.SelectedCells[0].Column : null)) as CsvTextColumn;

    /// <summary>R3a: column titles are editable, and the change can be undone.</summary>
    private void RenameTitle(int columnIndex)
    {
        if (Doc is not { } doc) return;
        CommitEdits();
        var prompt = new TextPromptWindow("Rename Column Title",
            $"New title for column {ColumnNames.Letter(columnIndex)}:", doc.TitleRow[columnIndex]) { Owner = this };
        if (prompt.ShowDialog() == true)
            Execute(EditCellsCommand.Create(doc, "Rename Column Title", [(doc.TitleRow, columnIndex, prompt.Value)]));
    }

    // ----- Selection helpers -----

    private void HasSelection_CanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = Grid.SelectedCells.Count > 0;
        e.Handled = true;
    }

    /// <summary>The selected cells grouped by row, rows in grid order, columns ascending.</summary>
    private List<(CsvRow Row, int ViewIndex, SortedSet<int> Columns)> SelectedCellsByRow()
    {
        var byItem = new Dictionary<object, SortedSet<int>>(ReferenceEqualityComparer.Instance);
        foreach (var cell in Grid.SelectedCells)
        {
            if (cell.Column is not CsvTextColumn col || cell.Item is not CsvRow) continue;
            if (!byItem.TryGetValue(cell.Item, out var set)) byItem[cell.Item] = set = [];
            set.Add(col.ColumnIndex);
        }

        var result = new List<(CsvRow, int, SortedSet<int>)>(byItem.Count);
        if (byItem.Count == 0 || _rows is null) return result;

        int index = 0;
        foreach (var item in _rows)   // one pass keeps rows in grid order, even for huge files
        {
            if (byItem.TryGetValue(item, out var cols))
            {
                result.Add(((CsvRow)item, index, cols));
                if (result.Count == byItem.Count) break;
            }
            index++;
        }
        return result;
    }

    /// <summary>True when every selected row is selected all the way across (e.g. by clicking row numbers).</summary>
    private bool IsWholeRowSelection(List<(CsvRow Row, int ViewIndex, SortedSet<int> Columns)> rows) =>
        rows.Count > 0 && rows.All(r => r.Columns.Count == Grid.Columns.Count);

    private void SelectRows(IReadOnlyList<CsvRow> rows)
    {
        if (rows.Count == 0) return;
        Grid.UnselectAllCells();
        foreach (var row in rows.Take(2000))
            foreach (var column in Grid.Columns)
                Grid.SelectedCells.Add(new DataGridCellInfo(row, column));
        Grid.ScrollIntoView(rows[0]);
        if (Grid.Columns.Count > 0) Grid.CurrentCell = new DataGridCellInfo(rows[0], Grid.Columns[0]);
    }

    // ----- Clipboard (plain text only, R5) -----

    /// <summary>Copies the selected cells as tab-separated plain text, which pastes cleanly into Excel.</summary>
    private void Copy_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        e.Handled = true;
        CopySelection();
    }

    private bool CopySelection()
    {
        var rows = SelectedCellsByRow();
        if (rows.Count == 0) return false;
        var allColumns = new SortedSet<int>(rows.SelectMany(r => r.Columns));

        var sb = new StringBuilder();
        foreach (var (row, _, cols) in rows)
        {
            bool first = true;
            foreach (int col in allColumns)
            {
                if (!first) sb.Append('\t');
                first = false;
                if (cols.Contains(col)) AppendClipboardCell(sb, row[col]);
            }
            sb.Append("\r\n");
        }

        try
        {
            Clipboard.SetText(sb.ToString(), TextDataFormat.UnicodeText);
            return true;
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            MessageBox.Show(this, "The clipboard is in use by another program. Please try again.", "Copy",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }
    }

    private static void AppendClipboardCell(StringBuilder sb, string value)
    {
        if (value.AsSpan().IndexOfAny("\t\r\n\"") < 0)
        {
            sb.Append(value);
            return;
        }
        sb.Append('"').Append(value.Replace("\"", "\"\"")).Append('"');
    }

    private void Cut_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        e.Handled = true;
        if (CopySelection()) ClearSelectedCells("Cut");
    }

    private void Paste_CanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = Doc is not null && Grid.SelectedCells.Count > 0 && Clipboard.ContainsText();
        e.Handled = true;
    }

    /// <summary>
    /// Pastes tab-separated plain text (e.g. from Excel) starting at the top-left selected cell.
    /// A single value pasted onto several selected cells fills them all. If the pasted block reaches past the
    /// last row or column, rows and columns are added to fit it, all in one undoable step.
    /// </summary>
    private void Paste_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        e.Handled = true;
        if (Doc is not { } doc || _rows is null) return;
        CommitEdits();

        string text;
        try { text = Clipboard.GetText(TextDataFormat.UnicodeText); }
        catch (System.Runtime.InteropServices.COMException) { return; }
        if (text.Length == 0) return;

        var selected = SelectedCellsByRow();
        if (selected.Count == 0) return;

        var parsed = DelimitedParser.Parse(text, '\t', honorQuotes: true).Rows;
        if (parsed.Count == 0) parsed = [new ParsedRow([""], 1)];
        var changes = new List<(CsvRow, int, string)>();

        if (parsed.Count == 1 && parsed[0].Cells.Length == 1)
        {
            string value = parsed[0].Cells[0];
            foreach (var (row, _, cols) in selected)
                foreach (int c in cols) changes.Add((row, c, value));
            Execute(EditCellsCommand.Create(doc, "Paste", changes));
            return;
        }

        // Grow the document so the whole block fits: columns on the right, rows at the bottom.
        int top = selected[0].ViewIndex;
        int left = selected.Min(r => r.Columns.Min);
        int width = parsed.Max(r => r.Cells.Length);
        int extraColumns = Math.Max(0, left + width - doc.ColumnCount);
        int extraRows = Math.Max(0, top + parsed.Count - _rows.Count);
        int columnCount = doc.ColumnCount + extraColumns;

        var parts = new List<IEditCommand>();
        if (extraColumns > 0) parts.Add(new AppendColumnsCommand(doc, extraColumns));
        AppendRowsCommand? addRows = extraRows > 0 ? new AppendRowsCommand(extraRows, columnCount) : null;
        if (addRows is not null) parts.Add(addRows);

        for (int r = 0; r < parsed.Count; r++)
        {
            int viewIndex = top + r;
            var row = viewIndex < _rows.Count ? (CsvRow)_rows[viewIndex]! : addRows!.NewRows[viewIndex - _rows.Count];
            var cells = parsed[r].Cells;
            for (int c = 0; c < cells.Length; c++) changes.Add((row, left + c, cells[c]));
        }
        if (EditCellsCommand.Create(doc, "Paste", changes, columnCount) is { } edits) parts.Add(edits);
        if (parts.Count == 0) return;

        // With filters on, the new rows are shown even though they haven't been checked against the filters.
        if (addRows is not null && VisibleRows is { } visible)
            foreach (var row in addRows.NewRows) visible.Add(row);

        Execute(parts.Count == 1 ? parts[0] : new CompositeCommand("Paste", parts));
        if (extraRows > 0 || extraColumns > 0)
        {
            string Plural(int n, string what) => n == 1 ? $"1 {what}" : $"{n:N0} {what}s";
            var added = new[] { extraRows > 0 ? Plural(extraRows, "row") : null, extraColumns > 0 ? Plural(extraColumns, "column") : null };
            _vm.StatusMessage = $"Added {string.Join(" and ", added.OfType<string>())} to fit the paste.";
        }
    }

    // ----- Clear and delete (R7) -----

    /// <summary>Delete key: deletes whole selected rows or columns, or clears the contents of selected cells.</summary>
    private void DeleteKey_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        e.Handled = true;
        var rows = SelectedCellsByRow();
        if (IsWholeRowSelection(rows)) DeleteRows(rows);
        else if (IsWholeColumnSelection()) DeleteColumns(SelectedColumns());
        else ClearSelectedCells("Clear Contents");
    }

    private void ClearCells_Executed(object sender, ExecutedRoutedEventArgs e) => ClearSelectedCells("Clear Contents");

    private void ClearSelectedCells(string name)
    {
        if (Doc is not { } doc) return;
        CommitEdits();
        var changes = SelectedCellsByRow().SelectMany(r => r.Columns.Select(c => (r.Row, c, "")));
        Execute(EditCellsCommand.Create(doc, name, changes.ToList()));
    }

    // ----- Insert -----

    private void Insert_CanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = Doc is not null && _rows is not null && !_vm.IsLoading;
        e.Handled = true;
    }

    /// <summary>Inserts an empty row above the topmost selected row (or the current row; the top if there's none).</summary>
    private void InsertRow_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (Doc is not { } doc || _rows is null) return;
        CommitEdits();

        int viewIndex = Grid.SelectedCells.Count > 0 ? SelectedCellsByRow().FirstOrDefault().ViewIndex
            : Grid.CurrentCell.Item is { } current ? _rows.IndexOf(current) : -1;
        int docIndex = viewIndex < 0 ? 0 : _rows.DocIndexOfView(viewIndex) ?? 0;   // the title row: above the first data row

        var insert = new InsertRowsCommand(doc, docIndex);
        // With filters on, the new row is shown even though it hasn't been checked against the filters.
        if (VisibleRows is { } visible)
            foreach (var row in insert.NewRows) visible.Add(row);
        Execute(insert);
    }

    private void DeleteRows_CanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = Doc is { Rows.Count: > 0 } && Grid.SelectedCells.Count > 0;
        e.Handled = true;
    }

    /// <summary>Deletes every row that has a selected cell. The column-title row is never deleted (R3a).</summary>
    private void DeleteRows_Executed(object sender, ExecutedRoutedEventArgs e) => DeleteRows(SelectedCellsByRow());

    private void DeleteRows(List<(CsvRow Row, int ViewIndex, SortedSet<int> Columns)> rows)
    {
        if (Doc is not { } doc || _rows is null) return;
        CommitEdits();

        var dataRows = rows.Where(r => !_rows.IsTitle(r.Row)).ToList();
        if (dataRows.Count == 0)
        {
            _vm.StatusMessage = "The column-title row can't be deleted.";
            return;
        }

        int firstView = dataRows[0].ViewIndex;
        var set = new HashSet<CsvRow>(dataRows.Select(r => r.Row), ReferenceEqualityComparer.Instance);
        var indexes = new List<int>(set.Count);
        for (int i = 0; i < doc.Rows.Count && indexes.Count < set.Count; i++)
            if (set.Contains(doc.Rows[i])) indexes.Add(i);
        doc.History.Execute(new DeleteRowsCommand(doc, indexes));

        // Put the cursor on the row that took the first deleted row's place.
        if (_rows.Count > 0 && Grid.Columns.Count > 0)
        {
            var next = _rows[Math.Min(firstView, _rows.Count - 1)]!;
            Grid.UnselectAllCells();
            Grid.CurrentCell = new DataGridCellInfo(next, Grid.Columns[0]);
            Grid.SelectedCells.Add(Grid.CurrentCell);
            Grid.ScrollIntoView(next);
        }
        if (rows.Count != dataRows.Count) _vm.StatusMessage = "The column-title row was not deleted.";
    }
}
