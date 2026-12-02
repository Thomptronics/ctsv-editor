namespace CtsvEditor.Core;

/// <summary>A row whose column count differs from most rows (R2).</summary>
/// <param name="RowIndex">0 for the column-title row, otherwise the data row number (1-based), as shown in the grid.</param>
/// <param name="Line">Line in the file where the row starts.</param>
/// <param name="ColumnCount">How many columns the row had in the file.</param>
public sealed record RaggedRowEntry(int RowIndex, int Line, int ColumnCount)
{
    public string Label => RowIndex == 0 ? "Title row" : $"Row {RowIndex}";
}

public sealed class RaggedRowReport
{
    /// <summary>The column count most rows have.</summary>
    public required int ExpectedColumns { get; init; }

    /// <summary>The width every row was padded to (the widest row's count).</summary>
    public required int PaddedToColumns { get; init; }

    public required IReadOnlyList<RaggedRowEntry> Entries { get; init; }

    /// <summary>How many rows were short and got empty cells added.</summary>
    public int PaddedRowCount { get; init; }

    public string Describe(RaggedRowEntry e)
    {
        string diff = e.ColumnCount < ExpectedColumns ? "fewer" : "more";
        return $"{e.Label} (line {e.Line}): {e.ColumnCount} columns, {diff} than the expected {ExpectedColumns}";
    }

    public string Summary
    {
        get
        {
            string rows = Entries.Count == 1 ? "1 row doesn't" : $"{Entries.Count:N0} rows don't";
            string first = $"{rows} have the expected {ExpectedColumns} columns.";
            if (PaddedRowCount == 0) return first;
            string padded = PaddedRowCount == 1 ? "1 row" : $"{PaddedRowCount:N0} rows";
            return $"{first} To keep all the data, every row now has {PaddedToColumns} columns: " +
                   $"empty cells were added to the end of {padded} with fewer.";
        }
    }

    public string FullText() =>
        Summary + Environment.NewLine + Environment.NewLine +
        string.Join(Environment.NewLine, Entries.Select(Describe));
}

public static class RaggedRowRepair
{
    /// <summary>
    /// Finds rows whose column count differs from the most common count and pads every short row
    /// with empty cells up to the widest row, so no data is lost. Returns null if all rows match.
    /// </summary>
    public static RaggedRowReport? Repair(List<string[]> rows, IReadOnlyList<int> startLines)
    {
        if (rows.Count == 0) return null;

        var counts = new Dictionary<int, int>();
        int max = 0;
        foreach (var r in rows)
        {
            counts[r.Length] = counts.GetValueOrDefault(r.Length) + 1;
            if (r.Length > max) max = r.Length;
        }
        if (counts.Count == 1) return null;

        // Most common count; ties go to the wider count.
        int expected = counts.OrderByDescending(kv => kv.Value).ThenByDescending(kv => kv.Key).First().Key;

        var entries = new List<RaggedRowEntry>();
        int padded = 0;
        for (int i = 0; i < rows.Count; i++)
        {
            int len = rows[i].Length;
            if (len != expected) entries.Add(new RaggedRowEntry(i, startLines[i], len));
            if (len < max)
            {
                var wider = new string[max];
                Array.Copy(rows[i], wider, len);
                Array.Fill(wider, string.Empty, len, max - len);
                rows[i] = wider;
                padded++;
            }
        }

        return new RaggedRowReport
        {
            ExpectedColumns = expected,
            PaddedToColumns = max,
            Entries = entries,
            PaddedRowCount = padded,
        };
    }
}
