using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CtsvEditor.Core;
using CtsvEditor.Core.Editing;

namespace CtsvEditor.App;

/// <summary>
/// R7: drag row numbers up or down to reorder rows. A blue line shows where the rows will land,
/// and the grid scrolls when the mouse nears its top or bottom edge. Esc cancels.
/// Data rows can't be dropped above the column-title row (R3a).
/// </summary>
public partial class MainWindow
{
    private const double AutoScrollZone = 24;

    private readonly DispatcherTimer _autoScrollTimer = new() { Interval = TimeSpan.FromMilliseconds(60) };
    private CsvRow? _pressedRow;
    private Point _pressPoint;
    private bool _selectOnlyPressedRowOnUp;
    private bool _dragging;
    private List<CsvRow> _draggedRows = [];
    private int _dropViewIndex = -1;

    private void Grid_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _pressedRow = null;
        _selectOnlyPressedRowOnUp = false;
        ColumnHeaderMouseDown(e);
        if (_rows is null || FindAncestor<DataGridRowHeader>(e.OriginalSource) is null) return;
        if (FindAncestor<DataGridRow>(e.OriginalSource) is not { Item: CsvRow row } || _rows.IsTitle(row)) return;

        CommitEdits();
        _pressedRow = row;
        _pressPoint = e.GetPosition(Grid);

        // Pressing on a row that is already part of a whole-row selection keeps the selection,
        // so several rows can be dragged together. A click without dragging selects just that row.
        if (Keyboard.Modifiers == ModifierKeys.None)
        {
            var selected = SelectedCellsByRow();
            if (IsWholeRowSelection(selected) && selected.Count > 1 && selected.Any(r => ReferenceEquals(r.Row, row)))
            {
                _selectOnlyPressedRowOnUp = true;
                Grid.Focus();
                e.Handled = true;
            }
        }
    }

    private void Grid_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragging)
        {
            UpdateDropIndicator(e.GetPosition(Grid));
            e.Handled = true;
            return;
        }
        if (ColumnHeaderMouseMove(e))
        {
            e.Handled = true;
            return;
        }

        if (_pressedRow is null || e.LeftButton != MouseButtonState.Pressed) return;
        var delta = e.GetPosition(Grid) - _pressPoint;
        if (Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        StartDrag();
        UpdateDropIndicator(e.GetPosition(Grid));
        e.Handled = true;
    }

    private void Grid_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragging)
        {
            int target = _dropViewIndex;
            var rows = _draggedRows;
            EndDrag();
            e.Handled = true;
            DropRows(rows, target);
            return;
        }
        if (ColumnHeaderMouseUp())
        {
            e.Handled = true;
            return;
        }

        if (_selectOnlyPressedRowOnUp && _pressedRow is { } row) SelectRows([row]);
        _pressedRow = null;
        _selectOnlyPressedRowOnUp = false;
    }

    private void Grid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_dragging && e.Key == Key.Escape)
        {
            EndDrag();
            e.Handled = true;
        }
        else if (_columnDragging && e.Key == Key.Escape)
        {
            EndColumnDrag();
            e.Handled = true;
        }
    }

    private void Grid_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_dragging && !ReferenceEquals(Mouse.Captured, Grid)) EndDrag();
        if (_columnDragging && !ReferenceEquals(Mouse.Captured, Grid)) EndColumnDrag();
    }

    private void StartDrag()
    {
        if (_pressedRow is null || _rows is null) return;
        var selected = SelectedCellsByRow();
        bool pressedIsSelected = selected.Any(r => ReferenceEquals(r.Row, _pressedRow));
        _draggedRows = IsWholeRowSelection(selected) && pressedIsSelected
            ? selected.Where(r => !_rows.IsTitle(r.Row)).Select(r => r.Row).ToList()
            : [_pressedRow];

        _dragging = true;
        _selectOnlyPressedRowOnUp = false;
        Mouse.Capture(Grid, CaptureMode.SubTree);
        DropIndicator.Visibility = Visibility.Visible;
        _autoScrollTimer.Start();
        _vm.StatusMessage = _draggedRows.Count == 1 ? "Moving 1 row — release to drop, Esc to cancel"
            : $"Moving {_draggedRows.Count:N0} rows — release to drop, Esc to cancel";
    }

    private void EndDrag()
    {
        _dragging = false;
        _pressedRow = null;
        _autoScrollTimer.Stop();
        DropIndicator.Visibility = Visibility.Collapsed;
        if (ReferenceEquals(Mouse.Captured, Grid)) Mouse.Capture(null);
        _vm.StatusMessage = "";
    }

    private void DropRows(List<CsvRow> rows, int dropViewIndex)
    {
        if (Doc is not { } doc || _rows is null || dropViewIndex < 0 || rows.Count == 0) return;

        // One pass to find the rows' current positions in the document.
        var set = new HashSet<CsvRow>(rows, ReferenceEqualityComparer.Instance);
        var indexes = new List<int>(rows.Count);
        for (int i = 0; i < doc.Rows.Count && indexes.Count < set.Count; i++)
            if (set.Contains(doc.Rows[i])) indexes.Add(i);

        var move = new MoveRowsCommand(doc, indexes, _rows.ToDocInsertIndex(dropViewIndex));
        if (!move.IsNoOp) doc.History.Execute(move);
    }

    private void AutoScrollTimer_Tick(object? sender, EventArgs e)
    {
        if (_columnDragging && FindDescendant<ScrollViewer>(Grid) is { } sideways)
        {
            AutoScrollColumns(sideways);
            return;
        }
        if (!_dragging || FindDescendant<ScrollViewer>(Grid) is not { } scroller) return;
        var p = Mouse.GetPosition(Grid);
        double top = HeaderHeight();
        double bottom = top + scroller.ViewportHeight * RowHeightEstimate();
        if (p.Y < top + AutoScrollZone) scroller.LineUp();
        else if (p.Y > Math.Min(bottom, Grid.ActualHeight) - AutoScrollZone) scroller.LineDown();
        else return;
        Dispatcher.BeginInvoke(() => UpdateDropIndicator(Mouse.GetPosition(Grid)), DispatcherPriority.Render);
    }

    /// <summary>Works out where the rows would land and moves the blue line there.</summary>
    private void UpdateDropIndicator(Point p)
    {
        if (_rows is null) return;
        int minIndex = _rows.TitleInline ? 1 : 0;   // never above the title row
        int index;
        double y;

        if (Grid.InputHitTest(p) is DependencyObject hit && FindAncestor<DataGridRow>(hit) is { } row)
        {
            index = row.GetIndex();
            var topLeft = row.TranslatePoint(new Point(0, 0), Grid);
            bool lowerHalf = p.Y > topLeft.Y + row.ActualHeight / 2;
            if (lowerHalf) index++;
            y = lowerHalf ? topLeft.Y + row.ActualHeight : topLeft.Y;
        }
        else
        {
            var visible = RealizedRows();
            if (visible.Count == 0) return;
            bool above = p.Y < visible[0].TranslatePoint(new Point(0, 0), Grid).Y;
            var edge = above ? visible[0] : visible[^1];
            index = edge.GetIndex() + (above ? 0 : 1);
            var edgeTop = edge.TranslatePoint(new Point(0, 0), Grid).Y;
            y = above ? edgeTop : edgeTop + edge.ActualHeight;
        }

        if (index < minIndex)
        {
            index = minIndex;
            if (Grid.ItemContainerGenerator.ContainerFromIndex(minIndex) is DataGridRow first)
                y = first.TranslatePoint(new Point(0, 0), Grid).Y;
        }

        _dropViewIndex = index;
        Canvas.SetLeft(DropIndicator, 0);
        Canvas.SetTop(DropIndicator, Math.Max(0, y - DropIndicator.Height / 2));
        DropIndicator.Width = Math.Max(0, Grid.ActualWidth - SystemParameters.VerticalScrollBarWidth);
    }

    private List<DataGridRow> RealizedRows()
    {
        var rows = new List<DataGridRow>();
        Collect(Grid);
        rows.Sort((a, b) => a.GetIndex().CompareTo(b.GetIndex()));
        return rows;

        void Collect(DependencyObject parent)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is DataGridRow { IsVisible: true } r) rows.Add(r);
                else Collect(child);
            }
        }
    }

    private double HeaderHeight() =>
        FindDescendant<DataGridColumnHeadersPresenter>(Grid) is { IsVisible: true } h ? h.ActualHeight : 0;

    private double RowHeightEstimate() => RealizedRows() is { Count: > 0 } r ? r[0].ActualHeight : Grid.MinRowHeight;

    private static T? FindAncestor<T>(object? start) where T : DependencyObject
    {
        var current = start as DependencyObject;
        while (current is not null and not T)
            current = current is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        return current as T;
    }

    private static T? FindDescendant<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) return match;
            if (FindDescendant<T>(child) is { } deeper) return deeper;
        }
        return null;
    }
}
