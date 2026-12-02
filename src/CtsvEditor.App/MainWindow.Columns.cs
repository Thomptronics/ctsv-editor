using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using CtsvEditor.Core;
using CtsvEditor.Core.Data;
using CtsvEditor.Core.Editing;

namespace CtsvEditor.App;

/// <summary>
/// Columns, like rows (R7): click a column header to select the column (Shift/Ctrl+click for several),
/// drag headers left or right to move columns (a blue line shows where they'll land; Esc cancels),
/// and delete or move the selected columns from the menus. Every change can be undone.
/// </summary>
public partial class MainWindow
{
    private CsvTextColumn? _pressedColumn;
    private int _columnAnchor = -1;
    private bool _columnDragging;
    private List<int> _draggedColumns = [];
    private int _columnDropIndex = -1;

    /// <summary>Above this many cells, columns aren't reselected after a move or undo (selecting is slow for huge files).</summary>
    private const long MaxCellsToReselect = 500_000;

    // ----- Which columns are selected -----

    /// <summary>Columns that have a selected cell (or the current cell's column), ascending.</summary>
    private SortedSet<int> SelectedColumns()
    {
        var result = new SortedSet<int>();
        foreach (var cell in Grid.SelectedCells)
            if (cell.Column is CsvTextColumn c) result.Add(c.ColumnIndex);
        if (result.Count == 0 && Grid.CurrentCell.Column is CsvTextColumn current) result.Add(current.ColumnIndex);
        return result;
    }

    /// <summary>True when every selected column is selected from top to bottom (e.g. by clicking column headers).</summary>
    private bool IsWholeColumnSelection()
    {
        if (_rows is not { Count: > 0 } rows || Grid.SelectedCells.Count == 0) return false;
        var perColumn = new Dictionary<int, int>();
        foreach (var cell in Grid.SelectedCells)
            if (cell.Column is CsvTextColumn c) perColumn[c.ColumnIndex] = perColumn.GetValueOrDefault(c.ColumnIndex) + 1;
        return perColumn.Count > 0 && perColumn.Values.All(n => n == rows.Count);
    }

    /// <summary>Selects whole columns, top to bottom, and puts the cursor at the top of the first one.</summary>
    private void SelectColumns(IEnumerable<int> columns, bool keepSelection = false)
    {
        if (_rows is not { Count: > 0 } rows) return;
        var cols = columns.Distinct().Order().Select(ColumnAt).OfType<CsvTextColumn>().ToList();
        if (cols.Count == 0) return;
        using var _ = new WaitCursor();
        if (!keepSelection) Grid.UnselectAllCells();
        foreach (var item in rows)
            foreach (var col in cols)
                Grid.SelectedCells.Add(new DataGridCellInfo(item, col));
        var top = rows[0]!;
        Grid.CurrentCell = new DataGridCellInfo(top, cols[0]);
        Grid.ScrollIntoView(top, cols[0]);
    }

    private void ColumnCommand_CanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = Doc is { ColumnCount: > 0 } && !_vm.IsLoading
            && (Grid.SelectedCells.Count > 0 || Grid.CurrentCell.Column is CsvTextColumn);
        e.Handled = true;
    }

    private void DeleteColumns_Executed(object sender, ExecutedRoutedEventArgs e) => DeleteColumns(SelectedColumns());

    private void MoveColumnsLeft_Executed(object sender, ExecutedRoutedEventArgs e) => MoveColumnsBy(SelectedColumns(), -1);

    private void MoveColumnsRight_Executed(object sender, ExecutedRoutedEventArgs e) => MoveColumnsBy(SelectedColumns(), +1);

    /// <summary>For the column header menu: the selected columns if the clicked one is among them, else just that one.</summary>
    private SortedSet<int> HeaderMenuColumns()
    {
        if (_headerMenuColumn is not { } clicked) return [];
        var selected = SelectedColumns();
        return selected.Contains(clicked.ColumnIndex) ? selected : [clicked.ColumnIndex];
    }

    private void HeaderDeleteColumns_Click(object sender, RoutedEventArgs e) => DeleteColumns(HeaderMenuColumns());

    private void HeaderMoveLeft_Click(object sender, RoutedEventArgs e) => MoveColumnsBy(HeaderMenuColumns(), -1);

    private void HeaderMoveRight_Click(object sender, RoutedEventArgs e) => MoveColumnsBy(HeaderMenuColumns(), +1);

    // ----- Insert, delete and move -----

    /// <summary>Inserts an empty column to the left of the leftmost selected column (or the current column).</summary>
    private void InsertColumn_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (Doc is not { } doc) return;
        CommitEdits();
        var selected = SelectedColumns();
        Execute(new InsertColumnsCommand(doc, selected.Count > 0 ? selected.Min : 0));
    }

    private void DeleteColumns(IReadOnlyCollection<int> columns)
    {
        if (Doc is not { } doc || columns.Count == 0) return;
        CommitEdits();
        if (columns.Count >= doc.ColumnCount)
        {
            _vm.StatusMessage = "A document needs at least one column, so not every column can be deleted.";
            return;
        }
        Execute(new DeleteColumnsCommand(doc, columns));
    }

    /// <summary>Moves the columns one place left (-1) or right (+1), keeping them together.</summary>
    private void MoveColumnsBy(IReadOnlyCollection<int> columns, int step)
    {
        if (Doc is not { } doc || columns.Count == 0) return;
        CommitEdits();
        int insertBefore = step < 0 ? columns.Min() - 1 : columns.Max() + 2;
        if (insertBefore < 0 || insertBefore > doc.ColumnCount)
        {
            _vm.StatusMessage = step < 0 ? "Already the first column." : "Already the last column.";
            return;
        }
        MoveColumns(columns, insertBefore);
    }

    private void MoveColumns(IReadOnlyCollection<int> columns, int insertBefore)
    {
        if (Doc is not { } doc) return;
        var move = new MoveColumnsCommand(doc, columns, insertBefore);
        if (!move.IsNoOp) Execute(move);
    }

    /// <summary>
    /// After columns are added, deleted or moved (or that is undone): carries column widths and filters along
    /// with their columns, rebuilds the grid, and puts the cursor on the affected columns.
    /// </summary>
    private void OnColumnsChanged(IChangesColumns change)
    {
        if (Doc is not { } doc || _vm.SelectedTab is not { } tab) return;
        var currentRow = Grid.CurrentCell.Item;
        int currentColumn = (Grid.CurrentCell.Column as CsvTextColumn)?.ColumnIndex ?? -1;
        SaveColumnWidths();

        var map = change.ColumnMap;
        var old = tab.ColumnWidths;
        double[]? estimates = map.Any(src => src < 0 || src >= old.Length) ? EstimateColumnWidths(doc) : null;
        tab.ColumnWidths = map.Select((src, j) => src >= 0 && src < old.Length ? old[src] : estimates![j]).ToArray();

        // Filters follow their column; a filter on a deleted column goes, and the rows it hid come back.
        var filters = tab.Filters.Values.ToList();
        tab.Filters.Clear();
        bool dropped = false;
        foreach (var f in filters)
        {
            int j = Array.IndexOf(map, f.Column);
            if (j < 0) dropped = true;
            else tab.Filters[j] = f with { Column = j };
        }
        if (dropped) tab.VisibleRows = RowFilter.Apply(doc.Rows, tab.Filters.Values);

        _rows = null;   // the grid's columns no longer match the widths; don't save them again
        RebuildGrid();
        OnDocumentShown();   // the Find window's column list

        // The cursor goes to the first affected column, or stays on its own column wherever that went.
        int target = change.AffectedColumns.Count > 0 ? change.AffectedColumns[0] : Array.IndexOf(map, currentColumn);

        // Moved columns, and deleted columns brought back by Undo, stay selected (as rows do), unless that's a lot of cells.
        bool reselect = change is MoveColumnsCommand || (change is DeleteColumnsCommand && map.Contains(-1));
        if (reselect && _rows is { Count: > 0 } all && (long)all.Count * change.AffectedColumns.Count <= MaxCellsToReselect)
        {
            var columns = change.AffectedColumns;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => SelectColumns(columns));
            return;
        }
        if (target >= 0 && _rows is { Count: > 0 } rows)
        {
            var item = currentRow is not null && rows.IndexOf(currentRow) >= 0 ? currentRow : rows[0]!;
            if (ColumnAt(target) is { } col)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
                {
                    Grid.CurrentCell = new DataGridCellInfo(item, col);
                    Grid.SelectedCells.Add(Grid.CurrentCell);
                    Grid.ScrollIntoView(item, col);
                });
            }
        }
    }

    // ----- Clicking and dragging column headers -----

    /// <summary>Mouse down on a column header (not its resize grip): remember it; a click selects, a drag moves.</summary>
    private void ColumnHeaderMouseDown(MouseButtonEventArgs e)
    {
        _pressedColumn = null;
        if (_rows is null || FindAncestor<Thumb>(e.OriginalSource) is not null) return;
        if (FindAncestor<DataGridColumnHeader>(e.OriginalSource) is not { Column: CsvTextColumn column }) return;
        CommitEdits();
        _pressedColumn = column;
        _pressPoint = e.GetPosition(Grid);
    }

    /// <summary>Starts a column drag once the mouse has moved far enough sideways. Returns true while dragging.</summary>
    private bool ColumnHeaderMouseMove(MouseEventArgs e)
    {
        if (_columnDragging)
        {
            UpdateColumnDropIndicator(e.GetPosition(Grid));
            return true;
        }
        if (_pressedColumn is null || e.LeftButton != MouseButtonState.Pressed) return false;
        if (Math.Abs((e.GetPosition(Grid) - _pressPoint).X) < SystemParameters.MinimumHorizontalDragDistance) return false;

        var selected = SelectedColumns();
        _draggedColumns = selected.Contains(_pressedColumn.ColumnIndex) && IsWholeColumnSelection()
            ? [.. selected]
            : [_pressedColumn.ColumnIndex];
        _columnDragging = true;
        Mouse.Capture(Grid, CaptureMode.SubTree);
        ColumnDropIndicator.Visibility = Visibility.Visible;
        _autoScrollTimer.Start();
        _vm.StatusMessage = _draggedColumns.Count == 1 ? "Moving 1 column — release to drop, Esc to cancel"
            : $"Moving {_draggedColumns.Count:N0} columns — release to drop, Esc to cancel";
        UpdateColumnDropIndicator(e.GetPosition(Grid));
        return true;
    }

    /// <summary>Drops dragged columns, or selects the clicked column. Returns true if it handled the mouse up.</summary>
    private bool ColumnHeaderMouseUp()
    {
        if (_columnDragging)
        {
            var columns = _draggedColumns;
            int target = _columnDropIndex;
            EndColumnDrag();
            if (target >= 0) MoveColumns(columns, target);
            return true;
        }
        if (_pressedColumn is not { } pressed) return false;
        _pressedColumn = null;

        int index = pressed.ColumnIndex;
        var mods = Keyboard.Modifiers;
        if (mods.HasFlag(ModifierKeys.Shift) && _columnAnchor >= 0 && _columnAnchor < Grid.Columns.Count)
        {
            int from = Math.Min(_columnAnchor, index), to = Math.Max(_columnAnchor, index);
            SelectColumns(Enumerable.Range(from, to - from + 1), keepSelection: mods.HasFlag(ModifierKeys.Control));
        }
        else
        {
            SelectColumns([index], keepSelection: mods.HasFlag(ModifierKeys.Control));
            _columnAnchor = index;
        }
        Grid.Focus();
        return false;   // let the header finish its own click (double-click still renames)
    }

    private void EndColumnDrag()
    {
        _columnDragging = false;
        _pressedColumn = null;
        _autoScrollTimer.Stop();
        ColumnDropIndicator.Visibility = Visibility.Collapsed;
        if (ReferenceEquals(Mouse.Captured, Grid)) Mouse.Capture(null);
        _vm.StatusMessage = "";
    }

    /// <summary>Scrolls sideways while dragging a column near the grid's left or right edge.</summary>
    private void AutoScrollColumns(ScrollViewer scroller)
    {
        var p = Mouse.GetPosition(Grid);
        double left = Grid.RowHeaderActualWidth + (Grid.FrozenColumnCount > 0 && ColumnAt(0) is { } first ? first.ActualWidth : 0);
        double right = Grid.ActualWidth - SystemParameters.VerticalScrollBarWidth;
        if (p.X < left + AutoScrollZone) scroller.LineLeft();
        else if (p.X > right - AutoScrollZone) scroller.LineRight();
        else return;
        Dispatcher.BeginInvoke(() => UpdateColumnDropIndicator(Mouse.GetPosition(Grid)), DispatcherPriority.Render);
    }

    /// <summary>Works out where the dragged columns would land and moves the blue line to that column edge.</summary>
    private void UpdateColumnDropIndicator(Point p)
    {
        var headers = RealizedColumnHeaders();
        if (headers.Count == 0) return;

        int index;
        double x;
        // A frozen first column sits on top of columns scrolled underneath it, so it wins.
        var hits = headers.Where(h => p.X >= h.Left && p.X < h.Left + h.Width).ToList();
        var hit = hits.FirstOrDefault(h => h.Index < Grid.FrozenColumnCount);
        if (hit.Header is null && hits.Count > 0) hit = hits[^1];
        if (hit.Header is not null)
        {
            bool rightHalf = p.X > hit.Left + hit.Width / 2;
            index = hit.Index + (rightHalf ? 1 : 0);
            x = rightHalf ? hit.Left + hit.Width : hit.Left;
        }
        else if (p.X < headers[0].Left)
        {
            index = headers[0].Index;
            x = headers[0].Left;
        }
        else
        {
            var last = headers.MaxBy(h => h.Left + h.Width);
            index = last.Index + 1;
            x = last.Left + last.Width;
        }

        _columnDropIndex = index;
        Canvas.SetTop(ColumnDropIndicator, 0);
        Canvas.SetLeft(ColumnDropIndicator, Math.Max(0, x - ColumnDropIndicator.Width / 2));
        ColumnDropIndicator.Height = Math.Max(0, Grid.ActualHeight - SystemParameters.HorizontalScrollBarHeight);
    }

    /// <summary>The column headers on screen, left to right, with their position in the grid.</summary>
    private List<(DataGridColumnHeader Header, int Index, double Left, double Width)> RealizedColumnHeaders()
    {
        var result = new List<(DataGridColumnHeader, int, double, double)>();
        Collect(Grid);
        result.Sort((a, b) => a.Item3.CompareTo(b.Item3));
        return result;

        void Collect(DependencyObject parent)
        {
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
                if (child is DataGridColumnHeader { Column: CsvTextColumn col, IsVisible: true } h)
                    result.Add((h, col.ColumnIndex, h.TranslatePoint(new Point(0, 0), Grid).X, h.ActualWidth));
                else Collect(child);
            }
        }
    }
}
