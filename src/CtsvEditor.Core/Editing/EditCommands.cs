namespace CtsvEditor.Core.Editing;

/// <summary>What an edit changes, so the UI knows what to refresh.</summary>
[Flags]
public enum EditKind
{
    Cells = 1,
    Titles = 2,
    RowOrder = 4,
    /// <summary>Columns were added, deleted or moved; the command implements <see cref="IChangesColumns"/>.</summary>
    Columns = 8,
}

/// <summary>An undoable change to a document.</summary>
public interface IEditCommand
{
    /// <summary>Short name for the Undo/Redo menu, e.g. "Edit Cell", "Delete 3 Rows".</summary>
    string Name { get; }

    EditKind Kind { get; }

    /// <summary>Rows to select after the command is applied or undone (may be empty).</summary>
    IReadOnlyList<CsvRow> AffectedRows { get; }

    void Apply(CsvDocument doc);
    void Revert(CsvDocument doc);
}

/// <summary>One cell's change. <see cref="Row"/> is the row object, so it stays correct when rows move.</summary>
public sealed record CellEdit(CsvRow Row, int Column, string OldValue, string NewValue);

/// <summary>Changes one or more cells: typing, paste, clear, replace (R6). Also used for column titles (R3a).</summary>
public sealed class EditCellsCommand : IEditCommand
{
    private readonly IReadOnlyList<CellEdit> _edits;

    public EditCellsCommand(string name, IReadOnlyList<CellEdit> edits, CsvRow titleRow)
    {
        Name = name;
        _edits = edits;
        Kind = edits.Any(e => ReferenceEquals(e.Row, titleRow)) ? EditKind.Cells | EditKind.Titles : EditKind.Cells;
    }

    public string Name { get; }
    public EditKind Kind { get; }
    public IReadOnlyList<CsvRow> AffectedRows => [];
    public IReadOnlyList<CellEdit> Edits => _edits;

    /// <summary>Builds a command from (row, column, new value) triples, skipping cells that wouldn't change.
    /// Returns null if nothing would change. <paramref name="columnCount"/> allows columns that don't exist yet
    /// but will when the command runs (a paste that first adds columns, see <see cref="CompositeCommand"/>).</summary>
    public static EditCellsCommand? Create(CsvDocument doc, string name, IEnumerable<(CsvRow Row, int Column, string Value)> changes,
        int columnCount = 0)
    {
        var edits = new List<CellEdit>();
        foreach (var (row, col, value) in changes)
        {
            if ((uint)col >= (uint)Math.Max(row.Count, columnCount)) continue;
            var old = row[col];
            if (old != value) edits.Add(new CellEdit(row, col, old, value));
        }
        return edits.Count == 0 ? null : new EditCellsCommand(name, edits, doc.TitleRow);
    }

    public void Apply(CsvDocument doc)
    {
        foreach (var e in _edits) e.Row.SetCell(e.Column, e.NewValue);
    }

    public void Revert(CsvDocument doc)
    {
        for (int i = _edits.Count - 1; i >= 0; i--) _edits[i].Row.SetCell(_edits[i].Column, _edits[i].OldValue);
    }
}

/// <summary>Deletes data rows (R7). The column-title row is never part of <see cref="CsvDocument.Rows"/>, so it can't be deleted.</summary>
public sealed class DeleteRowsCommand : IEditCommand
{
    private readonly int[] _indexes;   // ascending positions in doc.Rows before deleting
    private readonly CsvRow[] _rows;

    public DeleteRowsCommand(CsvDocument doc, IEnumerable<int> indexes)
    {
        _indexes = RowListOps.Normalize(indexes, doc.Rows.Count);
        if (_indexes.Length == 0) throw new ArgumentException("No rows to delete.", nameof(indexes));
        _rows = Array.ConvertAll(_indexes, i => doc.Rows[i]);
        Name = _rows.Length == 1 ? "Delete Row" : $"Delete {_rows.Length:N0} Rows";
    }

    public string Name { get; }
    public EditKind Kind => EditKind.RowOrder;
    public IReadOnlyList<CsvRow> AffectedRows { get; private set; } = [];

    public void Apply(CsvDocument doc)
    {
        RowListOps.RemoveAt(doc.Rows, _indexes);
        AffectedRows = [];
    }

    public void Revert(CsvDocument doc)
    {
        RowListOps.InsertAt(doc.Rows, _indexes, _rows);
        AffectedRows = _rows;
    }
}

/// <summary>Moves data rows to a new position, as when dragging them (R7). The moved rows end up together, in their original order.</summary>
public sealed class MoveRowsCommand : IEditCommand
{
    private readonly int[] _indexes;   // ascending positions before the move
    private readonly CsvRow[] _rows;
    private readonly int _newStart;    // position of the first moved row after the move

    /// <param name="insertBefore">Position in doc.Rows (before the move) that the rows should go in front of;
    /// doc.Rows.Count means the end.</param>
    public MoveRowsCommand(CsvDocument doc, IEnumerable<int> indexes, int insertBefore)
    {
        _indexes = RowListOps.Normalize(indexes, doc.Rows.Count);
        if (_indexes.Length == 0) throw new ArgumentException("No rows to move.", nameof(indexes));
        insertBefore = Math.Clamp(insertBefore, 0, doc.Rows.Count);
        _rows = Array.ConvertAll(_indexes, i => doc.Rows[i]);
        _newStart = insertBefore - _indexes.Count(i => i < insertBefore);
        Name = _rows.Length == 1 ? "Move Row" : $"Move {_rows.Length:N0} Rows";
    }

    public string Name { get; }
    public EditKind Kind => EditKind.RowOrder;
    public IReadOnlyList<CsvRow> AffectedRows => _rows;

    /// <summary>True if the move wouldn't change the order (e.g. dropping a row where it already is).</summary>
    public bool IsNoOp
    {
        get
        {
            for (int k = 0; k < _indexes.Length; k++)
                if (_indexes[k] != _newStart + k) return false;
            return true;
        }
    }

    public void Apply(CsvDocument doc)
    {
        RowListOps.RemoveAt(doc.Rows, _indexes);
        doc.Rows.InsertRange(_newStart, _rows);
    }

    public void Revert(CsvDocument doc)
    {
        doc.Rows.RemoveRange(_newStart, _rows.Length);
        RowListOps.InsertAt(doc.Rows, _indexes, _rows);
    }
}

/// <summary>O(n) bulk operations on large row lists.</summary>
internal static class RowListOps
{
    public static int[] Normalize(IEnumerable<int> indexes, int count)
    {
        var result = indexes.Where(i => i >= 0 && i < count).Distinct().ToArray();
        Array.Sort(result);
        return result;
    }

    /// <summary>Removes the rows at the given ascending positions.</summary>
    public static void RemoveAt(List<CsvRow> rows, int[] sortedIndexes)
    {
        if (sortedIndexes.Length == 1)
        {
            rows.RemoveAt(sortedIndexes[0]);
            return;
        }
        int write = sortedIndexes[0], next = 0;
        for (int read = sortedIndexes[0]; read < rows.Count; read++)
        {
            if (next < sortedIndexes.Length && sortedIndexes[next] == read) { next++; continue; }
            rows[write++] = rows[read];
        }
        rows.RemoveRange(write, rows.Count - write);
    }

    /// <summary>Inserts rows so that each ends up at its given ascending final position.</summary>
    public static void InsertAt(List<CsvRow> rows, int[] sortedIndexes, CsvRow[] items)
    {
        if (sortedIndexes.Length == 1)
        {
            rows.Insert(sortedIndexes[0], items[0]);
            return;
        }
        int oldCount = rows.Count;
        rows.AddRange(items);   // grow to the final size
        int read = oldCount - 1;
        int k = items.Length - 1;
        for (int write = rows.Count - 1; write >= sortedIndexes[0]; write--)
        {
            if (k >= 0 && sortedIndexes[k] == write) rows[write] = items[k--];
            else rows[write] = rows[read--];
        }
    }
}
