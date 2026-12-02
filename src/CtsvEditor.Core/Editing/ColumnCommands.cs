namespace CtsvEditor.Core.Editing;

/// <summary>
/// A command that adds, deletes or moves columns (<see cref="EditKind.Columns"/>). After each Apply or Revert it
/// says where every column came from, so the window can carry column widths and filters along.
/// </summary>
public interface IChangesColumns
{
    /// <summary>For each column after the last Apply or Revert, its position before it, or -1 for a new column.</summary>
    int[] ColumnMap { get; }

    /// <summary>Columns (positions after the last Apply or Revert) to select or move the cursor to.</summary>
    IReadOnlyList<int> AffectedColumns { get; }
}

internal static class ColumnOps
{
    /// <summary>The title row and every data row: each has one cell per column.</summary>
    public static CsvRow[] AllRows(CsvDocument doc)
    {
        var rows = new CsvRow[doc.Rows.Count + 1];
        rows[0] = doc.TitleRow;
        doc.Rows.CopyTo(rows, 1);
        return rows;
    }

    public static void Rearrange(CsvDocument doc, int[] sourceOf)
    {
        doc.TitleRow.Rearrange(sourceOf);
        foreach (var row in doc.Rows) row.Rearrange(sourceOf);
        doc.ColumnCount = sourceOf.Length;
    }

    /// <summary>The map that undoes <paramref name="sourceOf"/> (a reordering of <paramref name="count"/> columns).</summary>
    public static int[] Inverse(int[] sourceOf, int count)
    {
        var inverse = Enumerable.Repeat(-1, count).ToArray();
        for (int j = 0; j < sourceOf.Length; j++)
            if (sourceOf[j] >= 0) inverse[sourceOf[j]] = j;
        return inverse;
    }

    public static int[] Identity(int count) => Enumerable.Range(0, count).ToArray();
}

/// <summary>Deletes columns, from the title row and every data row. At least one column always remains.</summary>
public sealed class DeleteColumnsCommand : IEditCommand, IChangesColumns
{
    private readonly int[] _columns;   // ascending positions before deleting
    private readonly int _countBefore;
    private readonly int[] _kept;      // positions before deleting of the columns that stay
    private CsvRow[] _rows = [];
    private string[][] _values = [];   // per row, the deleted cells
    private bool[][] _quoted = [];     // per row, whether each deleted cell was quoted in the file

    public DeleteColumnsCommand(CsvDocument doc, IEnumerable<int> columns)
    {
        _countBefore = doc.ColumnCount;
        _columns = RowListOps.Normalize(columns, _countBefore);
        if (_columns.Length == 0) throw new ArgumentException("No columns to delete.", nameof(columns));
        if (_columns.Length >= _countBefore) throw new ArgumentException("At least one column must remain.", nameof(columns));
        _kept = Enumerable.Range(0, _countBefore).Except(_columns).ToArray();
        Name = _columns.Length == 1 ? "Delete Column" : $"Delete {_columns.Length:N0} Columns";
    }

    public string Name { get; }
    public EditKind Kind => EditKind.Columns;
    public IReadOnlyList<CsvRow> AffectedRows => [];
    public int[] ColumnMap { get; private set; } = [];
    public IReadOnlyList<int> AffectedColumns { get; private set; } = [];

    public void Apply(CsvDocument doc)
    {
        // The rows are remembered, not looked up again on undo: rows deleted or added by later commands
        // have been put back by the time this one is undone, so these are exactly the rows to restore.
        _rows = ColumnOps.AllRows(doc);
        _values = new string[_rows.Length][];
        _quoted = new bool[_rows.Length][];
        for (int i = 0; i < _rows.Length; i++)
        {
            var row = _rows[i];
            _values[i] = Array.ConvertAll(_columns, c => row[c]);
            _quoted[i] = Array.ConvertAll(_columns, row.IsQuoted);
        }
        ColumnOps.Rearrange(doc, _kept);
        ColumnMap = _kept;
        AffectedColumns = [Math.Min(_columns[0], _kept.Length - 1)];
    }

    public void Revert(CsvDocument doc)
    {
        // Back to the old layout: kept columns come from their current positions, deleted ones are refilled (-1).
        var sourceOf = ColumnOps.Inverse(_kept, _countBefore);
        for (int i = 0; i < _rows.Length; i++) _rows[i].Rearrange(sourceOf, _values[i], _quoted[i]);
        doc.ColumnCount = _countBefore;
        ColumnMap = sourceOf;
        AffectedColumns = _columns;
    }
}

/// <summary>Moves columns to a new position, as when dragging them. The moved columns end up together, in their original order.</summary>
public sealed class MoveColumnsCommand : IEditCommand, IChangesColumns
{
    private readonly int[] _sourceOf;   // the order after the move
    private readonly int[] _columns;    // ascending positions before the move
    private readonly int _newStart;

    /// <param name="insertBefore">Column position (before the move) that the columns should go in front of;
    /// the column count means the end.</param>
    public MoveColumnsCommand(CsvDocument doc, IEnumerable<int> columns, int insertBefore)
    {
        int count = doc.ColumnCount;
        _columns = RowListOps.Normalize(columns, count);
        if (_columns.Length == 0) throw new ArgumentException("No columns to move.", nameof(columns));
        insertBefore = Math.Clamp(insertBefore, 0, count);
        _newStart = insertBefore - _columns.Count(c => c < insertBefore);
        var rest = Enumerable.Range(0, count).Except(_columns).ToList();
        rest.InsertRange(_newStart, _columns);
        _sourceOf = [.. rest];
        Name = _columns.Length == 1 ? "Move Column" : $"Move {_columns.Length:N0} Columns";
    }

    public string Name { get; }
    public EditKind Kind => EditKind.Columns;
    public IReadOnlyList<CsvRow> AffectedRows => [];
    public int[] ColumnMap { get; private set; } = [];
    public IReadOnlyList<int> AffectedColumns { get; private set; } = [];

    /// <summary>True if the move wouldn't change the order (e.g. dropping a column where it already is).</summary>
    public bool IsNoOp => _sourceOf.Select((src, j) => src == j).All(same => same);

    public void Apply(CsvDocument doc)
    {
        ColumnOps.Rearrange(doc, _sourceOf);
        ColumnMap = _sourceOf;
        AffectedColumns = Enumerable.Range(_newStart, _columns.Length).ToArray();
    }

    public void Revert(CsvDocument doc)
    {
        var inverse = ColumnOps.Inverse(_sourceOf, _sourceOf.Length);
        ColumnOps.Rearrange(doc, inverse);
        ColumnMap = inverse;
        AffectedColumns = _columns;
    }
}

/// <summary>Inserts empty columns in front of a column (title cells empty too).</summary>
public sealed class InsertColumnsCommand : IEditCommand, IChangesColumns
{
    private readonly int _countBefore;
    private readonly int _index;
    private readonly int _added;

    /// <param name="index">Column position the new columns go in front of; the column count means the end.</param>
    public InsertColumnsCommand(CsvDocument doc, int index, int count = 1)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        _countBefore = doc.ColumnCount;
        _index = Math.Clamp(index, 0, _countBefore);
        _added = count;
        Name = count == 1 ? "Insert Column" : $"Insert {count:N0} Columns";
    }

    public string Name { get; }
    public EditKind Kind => EditKind.Columns;
    public IReadOnlyList<CsvRow> AffectedRows => [];
    public int[] ColumnMap { get; private set; } = [];
    public IReadOnlyList<int> AffectedColumns { get; private set; } = [];

    public void Apply(CsvDocument doc)
    {
        var sourceOf = Enumerable.Range(0, _index)
            .Concat(Enumerable.Repeat(-1, _added))
            .Concat(Enumerable.Range(_index, _countBefore - _index)).ToArray();
        ColumnOps.Rearrange(doc, sourceOf);
        ColumnMap = sourceOf;
        AffectedColumns = Enumerable.Range(_index, _added).ToArray();
    }

    public void Revert(CsvDocument doc)
    {
        var sourceOf = Enumerable.Range(0, _index)
            .Concat(Enumerable.Range(_index + _added, _countBefore - _index)).ToArray();
        ColumnOps.Rearrange(doc, sourceOf);
        ColumnMap = sourceOf;
        AffectedColumns = _countBefore == 0 ? [] : [Math.Min(_index, _countBefore - 1)];
    }
}

/// <summary>Inserts empty data rows in front of a row.</summary>
public sealed class InsertRowsCommand : IEditCommand
{
    private readonly int _index;
    private readonly CsvRow[] _rows;

    /// <param name="index">Position in doc.Rows the new rows go in front of; doc.Rows.Count means the end.</param>
    public InsertRowsCommand(CsvDocument doc, int index, int count = 1)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        _index = Math.Clamp(index, 0, doc.Rows.Count);
        _rows = new CsvRow[count];
        for (int i = 0; i < count; i++) _rows[i] = new CsvRow(Enumerable.Repeat(string.Empty, doc.ColumnCount).ToArray());
        Name = count == 1 ? "Insert Row" : $"Insert {count:N0} Rows";
    }

    public string Name { get; }
    public EditKind Kind => EditKind.RowOrder;
    public IReadOnlyList<CsvRow> AffectedRows { get; private set; } = [];

    /// <summary>The rows this command adds (the same objects every time it is redone).</summary>
    public IReadOnlyList<CsvRow> NewRows => _rows;

    public void Apply(CsvDocument doc)
    {
        doc.Rows.InsertRange(_index, _rows);
        AffectedRows = _rows;
    }

    public void Revert(CsvDocument doc)
    {
        doc.Rows.RemoveRange(_index, _rows.Length);
        AffectedRows = [];
    }
}

/// <summary>Adds empty columns after the last one (used when a paste needs more room).</summary>
public sealed class AppendColumnsCommand : IEditCommand, IChangesColumns
{
    private readonly int _countBefore;
    private readonly int _added;

    public AppendColumnsCommand(CsvDocument doc, int count)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        _countBefore = doc.ColumnCount;
        _added = count;
        Name = count == 1 ? "Add Column" : $"Add {count:N0} Columns";
    }

    public string Name { get; }
    public EditKind Kind => EditKind.Columns;
    public IReadOnlyList<CsvRow> AffectedRows => [];
    public int[] ColumnMap { get; private set; } = [];
    public IReadOnlyList<int> AffectedColumns { get; private set; } = [];

    public void Apply(CsvDocument doc)
    {
        var sourceOf = ColumnOps.Identity(_countBefore).Concat(Enumerable.Repeat(-1, _added)).ToArray();
        ColumnOps.Rearrange(doc, sourceOf);
        ColumnMap = sourceOf;
        AffectedColumns = Enumerable.Range(_countBefore, _added).ToArray();
    }

    public void Revert(CsvDocument doc)
    {
        ColumnOps.Rearrange(doc, ColumnOps.Identity(_countBefore));
        ColumnMap = ColumnOps.Identity(_countBefore);
        AffectedColumns = [];
    }
}

/// <summary>Adds empty rows at the end of the data rows (used when a paste needs more room).</summary>
public sealed class AppendRowsCommand : IEditCommand
{
    private readonly CsvRow[] _rows;

    /// <param name="columnCount">Cells in each new row: the document's column count when this command runs.</param>
    public AppendRowsCommand(int count, int columnCount)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        _rows = new CsvRow[count];
        for (int i = 0; i < count; i++) _rows[i] = new CsvRow(Enumerable.Repeat(string.Empty, columnCount).ToArray());
        Name = count == 1 ? "Add Row" : $"Add {count:N0} Rows";
    }

    public string Name { get; }
    public EditKind Kind => EditKind.RowOrder;
    public IReadOnlyList<CsvRow> AffectedRows => [];

    /// <summary>The rows this command adds (the same objects every time it is redone).</summary>
    public IReadOnlyList<CsvRow> NewRows => _rows;

    public void Apply(CsvDocument doc) => doc.Rows.AddRange(_rows);

    public void Revert(CsvDocument doc) => doc.Rows.RemoveRange(doc.Rows.Count - _rows.Length, _rows.Length);
}

/// <summary>Several commands that are done and undone as one step, e.g. a paste that adds rows and columns first.</summary>
public sealed class CompositeCommand : IEditCommand, IChangesColumns
{
    private readonly IEditCommand[] _parts;

    public CompositeCommand(string name, IEnumerable<IEditCommand> parts)
    {
        _parts = parts.ToArray();
        if (_parts.Length == 0) throw new ArgumentException("No commands.", nameof(parts));
        Name = name;
        Kind = _parts.Aggregate((EditKind)0, (k, p) => k | p.Kind);
    }

    public string Name { get; }
    public EditKind Kind { get; }
    public IReadOnlyList<IEditCommand> Parts => _parts;
    public IReadOnlyList<CsvRow> AffectedRows => [];
    public int[] ColumnMap { get; private set; } = [];
    public IReadOnlyList<int> AffectedColumns { get; private set; } = [];

    public void Apply(CsvDocument doc)
    {
        foreach (var p in _parts) p.Apply(doc);
        Track(doc, _parts);
    }

    public void Revert(CsvDocument doc)
    {
        for (int i = _parts.Length - 1; i >= 0; i--) _parts[i].Revert(doc);
        Track(doc, _parts.Reverse());
    }

    /// <summary>Combines the column maps of the parts, in the order they just ran.</summary>
    private void Track(CsvDocument doc, IEnumerable<IEditCommand> ranInOrder)
    {
        var maps = ranInOrder.OfType<IChangesColumns>().ToList();
        var result = ColumnOps.Identity(doc.ColumnCount);
        for (int k = maps.Count - 1; k >= 0; k--)
            for (int j = 0; j < result.Length; j++)
                if (result[j] >= 0) result[j] = maps[k].ColumnMap[result[j]];
        ColumnMap = result;   // no AffectedColumns: the cursor stays where it was (e.g. where a paste started)
    }
}
