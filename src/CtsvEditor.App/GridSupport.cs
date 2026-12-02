using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using CtsvEditor.Core;

namespace CtsvEditor.App;

/// <summary>
/// The grid's rows: the document's data rows, optionally preceded by the column-title row
/// (when "Freeze top row" is off, R4). Wraps the document's list without copying it.
/// </summary>
public sealed class RowsView(CsvDocument doc, bool titleInline) : IList
{
    public CsvDocument Document { get; } = doc;

    /// <summary>True when the title row is the first grid row rather than the column headers.</summary>
    public bool TitleInline { get; } = titleInline;

    private int Offset => TitleInline ? 1 : 0;

    public int Count => Document.Rows.Count + Offset;

    public object? this[int index]
    {
        get => TitleInline && index == 0 ? Document.TitleRow : Document.Rows[index - Offset];
        set => throw new NotSupportedException();
    }

    public bool IsTitle(object? item) => ReferenceEquals(item, Document.TitleRow);

    /// <summary>Converts a grid row position to a position in <see cref="CsvDocument.Rows"/> (clamped at 0).</summary>
    public int ToDocIndex(int viewIndex) => Math.Max(0, viewIndex - Offset);

    public int IndexOf(object? value)
    {
        if (value is not CsvRow row) return -1;
        if (IsTitle(row)) return TitleInline ? 0 : -1;
        int i = Document.Rows.IndexOf(row);
        return i < 0 ? -1 : i + Offset;
    }

    public bool Contains(object? value) => IndexOf(value) >= 0;

    public IEnumerator GetEnumerator()
    {
        if (TitleInline) yield return Document.TitleRow;
        foreach (var r in Document.Rows) yield return r;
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

    public static RoutedUICommand RenameTitle { get; } = new("Rename Column Title…", nameof(RenameTitle), typeof(AppCommands));

    public static RoutedUICommand ClearCells { get; } = new("Clear Contents", nameof(ClearCells), typeof(AppCommands));
}
