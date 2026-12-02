using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using CtsvEditor.Core;

namespace CtsvEditor.App;

/// <summary>
/// The grid's rows: the document's data rows, optionally preceded by the column-title row
/// (when "Freeze top row" is off, R4), and optionally limited to the rows a filter lets through.
/// Wraps the document's list without copying it; call <see cref="Rebuild"/> after rows move.
/// </summary>
public sealed class RowsView : IList
{
    private readonly IReadOnlySet<CsvRow>? _filter;
    private int[]? _visible;   // positions in Document.Rows of the rows the filter shows, ascending

    public RowsView(CsvDocument doc, bool titleInline, IReadOnlySet<CsvRow>? filter)
    {
        Document = doc;
        TitleInline = titleInline;
        _filter = filter;
        Rebuild();
    }

    public CsvDocument Document { get; }

    /// <summary>True when the title row is the first grid row rather than the column headers.</summary>
    public bool TitleInline { get; }

    public bool IsFiltered => _filter is not null;

    private int Offset => TitleInline ? 1 : 0;

    /// <summary>Number of data rows shown (excluding the title row).</summary>
    public int DataCount => _visible?.Length ?? Document.Rows.Count;

    public int Count => DataCount + Offset;

    /// <summary>Recomputes which document positions are shown, after rows are deleted, moved or sorted.</summary>
    public void Rebuild()
    {
        if (_filter is null)
        {
            _visible = null;
            return;
        }
        var rows = Document.Rows;
        var list = new List<int>(Math.Min(rows.Count, _filter.Count));
        for (int i = 0; i < rows.Count; i++)
            if (_filter.Contains(rows[i])) list.Add(i);
        _visible = [.. list];
    }

    public object? this[int index]
    {
        get => TitleInline && index == 0 ? Document.TitleRow : Document.Rows[DocIndexAt(index - Offset)];
        set => throw new NotSupportedException();
    }

    private int DocIndexAt(int dataIndex) => _visible is null ? dataIndex : _visible[dataIndex];

    public bool IsTitle(object? item) => ReferenceEquals(item, Document.TitleRow);

    /// <summary>Position in <see cref="CsvDocument.Rows"/> of the row at a grid position, or null for the title row.</summary>
    public int? DocIndexOfView(int viewIndex) =>
        viewIndex < Offset || viewIndex >= Count ? null : DocIndexAt(viewIndex - Offset);

    /// <summary>Grid position of a document row, or -1 if the filter hides it.</summary>
    public int ViewIndexOfDoc(int docIndex)
    {
        if (_visible is null) return docIndex + Offset;
        int k = Array.BinarySearch(_visible, docIndex);
        return k < 0 ? -1 : k + Offset;
    }

    /// <summary>
    /// For dropping rows in front of grid position <paramref name="viewIndex"/>: the matching position in
    /// <see cref="CsvDocument.Rows"/>. Past the last shown row means just after that row.
    /// </summary>
    public int ToDocInsertIndex(int viewIndex)
    {
        int k = viewIndex - Offset;
        if (k <= 0) return DataCount == 0 ? 0 : DocIndexAt(0);   // never above the title row
        if (k >= DataCount) return DataCount == 0 ? Document.Rows.Count : DocIndexAt(DataCount - 1) + 1;
        return DocIndexAt(k);
    }

    private int _lastFound = -1;

    public int IndexOf(object? value)
    {
        if (value is not CsvRow row) return -1;
        if (IsTitle(row)) return TitleInline ? 0 : -1;
        int i = FindInDocument(row);
        return i < 0 ? -1 : ViewIndexOfDoc(i);
    }

    /// <summary>
    /// Position of a row in the document. The grid asks for one row after another (e.g. selecting a whole column
    /// adds every row's cell in order), so look next to the last answer first instead of scanning every time.
    /// </summary>
    private int FindInDocument(CsvRow row)
    {
        var rows = Document.Rows;
        for (int k = _lastFound; k <= _lastFound + 1; k++)
            if (k >= 0 && k < rows.Count && ReferenceEquals(rows[k], row)) return _lastFound = k;
        return _lastFound = rows.IndexOf(row);
    }

    public bool Contains(object? value) => IndexOf(value) >= 0;

    public IEnumerator GetEnumerator()
    {
        for (int i = 0; i < Count; i++) yield return this[i];
    }

    public void CopyTo(Array array, int index)
    {
        foreach (var item in this) array.SetValue(item, index++);
    }

    public bool IsReadOnly => true;
    public bool IsFixedSize => true;
    public bool IsSynchronized => false;
    public object SyncRoot => this;
    public int Add(object? value) => throw new NotSupportedException();
    public void Clear() => throw new NotSupportedException();
    public void Insert(int index, object? value) => throw new NotSupportedException();
    public void Remove(object? value) => throw new NotSupportedException();
    public void RemoveAt(int index) => throw new NotSupportedException();
}
/// <summary>
/// A text column bound to one cell position. It shows line breaks as ⏎ (one-line rows) but edits the
/// real text, plain text only (R5). Alt+Enter inserts a line break while editing.
/// </summary>
public sealed class CsvTextColumn : DataGridTextColumn
{
    private readonly string _lineBreak;

    public CsvTextColumn(int columnIndex, string lineBreak)
    {
        ColumnIndex = columnIndex;
        _lineBreak = lineBreak;
        Binding = new Binding($"[{columnIndex}]") { Mode = BindingMode.OneWay, Converter = CellDisplayConverter.Instance };
    }

    public int ColumnIndex { get; }

    /// <summary>
    /// The display binding is one-way on purpose (edits become undoable commands instead), but WPF would
    /// treat a one-way column as read-only. Keep it editable.
    /// </summary>
    protected override bool OnCoerceIsReadOnly(bool baseValue) => baseValue;

    protected override FrameworkElement GenerateEditingElement(DataGridCell cell, object dataItem)
    {
        var box = (TextBox)base.GenerateEditingElement(cell, dataItem);
        // Edit the raw value, not the ⏎ display text. One-way: the window turns the result into an undoable command.
        BindingOperations.SetBinding(box, TextBox.TextProperty,
            new Binding($"[{ColumnIndex}]") { Mode = BindingMode.OneWay });
        box.PreviewKeyDown += EditorPreviewKeyDown;
        return box;
    }

    private void EditorPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.System && e.SystemKey == Key.Enter && sender is TextBox box)
        {
            box.SelectedText = _lineBreak;
            box.CaretIndex = box.SelectionStart + box.SelectionLength;
            box.SelectionLength = 0;
            e.Handled = true;
        }
    }
}

public static class AppCommands
{
    public static RoutedUICommand DeleteRows { get; } = new("Delete Row(s)", nameof(DeleteRows), typeof(AppCommands),
        [new KeyGesture(Key.OemMinus, ModifierKeys.Control, "Ctrl+-"), new KeyGesture(Key.Subtract, ModifierKeys.Control)]);

    public static RoutedUICommand DeleteColumns { get; } = new("Delete Column(s)", nameof(DeleteColumns), typeof(AppCommands));

    public static RoutedUICommand InsertRow { get; } = new("Insert Row", nameof(InsertRow), typeof(AppCommands));

    public static RoutedUICommand InsertColumn { get; } = new("Insert Column", nameof(InsertColumn), typeof(AppCommands));

    public static RoutedUICommand MoveColumnsLeft { get; } = new("Move Column(s) Left", nameof(MoveColumnsLeft), typeof(AppCommands));

    public static RoutedUICommand MoveColumnsRight { get; } = new("Move Column(s) Right", nameof(MoveColumnsRight), typeof(AppCommands));

    public static RoutedUICommand RenameTitle { get; } = new("Rename Column Title…", nameof(RenameTitle), typeof(AppCommands));

    public static RoutedUICommand ClearCells { get; } = new("Clear Contents", nameof(ClearCells), typeof(AppCommands));

    public static RoutedUICommand FindNext { get; } = new("Find Next", nameof(FindNext), typeof(AppCommands),
        [new KeyGesture(Key.F3)]);

    public static RoutedUICommand FindPrevious { get; } = new("Find Previous", nameof(FindPrevious), typeof(AppCommands),
        [new KeyGesture(Key.F3, ModifierKeys.Shift)]);

    public static RoutedUICommand GoTo { get; } = new("Go To…", nameof(GoTo), typeof(AppCommands),
        [new KeyGesture(Key.G, ModifierKeys.Control)]);

    public static RoutedUICommand Sort { get; } = new("Sort…", nameof(Sort), typeof(AppCommands));

    public static RoutedUICommand Filter { get; } = new("Filter…", nameof(Filter), typeof(AppCommands),
        [new KeyGesture(Key.L, ModifierKeys.Control | ModifierKeys.Shift)]);

    public static RoutedUICommand ReapplyFilters { get; } = new("Reapply Filters", nameof(ReapplyFilters), typeof(AppCommands),
        [new KeyGesture(Key.L, ModifierKeys.Control | ModifierKeys.Alt)]);

    public static RoutedUICommand ClearFilters { get; } = new("Clear All Filters", nameof(ClearFilters), typeof(AppCommands));

    public static RoutedUICommand CloseTab { get; } = new("Close", nameof(CloseTab), typeof(AppCommands),
        [new KeyGesture(Key.W, ModifierKeys.Control), new KeyGesture(Key.F4, ModifierKeys.Control)]);

    public static RoutedUICommand NextTab { get; } = new("Next Tab", nameof(NextTab), typeof(AppCommands));

    public static RoutedUICommand PreviousTab { get; } = new("Previous Tab", nameof(PreviousTab), typeof(AppCommands));

    // Ctrl+− already deletes rows (as in Excel), so zooming out is Ctrl+Shift+−. Ctrl+mouse wheel also zooms.
    public static RoutedUICommand ZoomIn { get; } = new("Zoom In", nameof(ZoomIn), typeof(AppCommands),
        [new KeyGesture(Key.OemPlus, ModifierKeys.Control, "Ctrl+="), new KeyGesture(Key.OemPlus, ModifierKeys.Control | ModifierKeys.Shift),
         new KeyGesture(Key.Add, ModifierKeys.Control | ModifierKeys.Shift)]);

    public static RoutedUICommand ZoomOut { get; } = new("Zoom Out", nameof(ZoomOut), typeof(AppCommands),
        [new KeyGesture(Key.OemMinus, ModifierKeys.Control | ModifierKeys.Shift, "Ctrl+Shift+-"),
         new KeyGesture(Key.Subtract, ModifierKeys.Control | ModifierKeys.Shift)]);

    public static RoutedUICommand ZoomReset { get; } = new("Reset Zoom", nameof(ZoomReset), typeof(AppCommands),
        [new KeyGesture(Key.D0, ModifierKeys.Control, "Ctrl+0"), new KeyGesture(Key.NumPad0, ModifierKeys.Control)]);

    public static RoutedUICommand ExportHtml { get; } = new("Export to HTML…", nameof(ExportHtml), typeof(AppCommands));

    public static RoutedUICommand Settings { get; } = new("Settings…", nameof(Settings), typeof(AppCommands));
}
