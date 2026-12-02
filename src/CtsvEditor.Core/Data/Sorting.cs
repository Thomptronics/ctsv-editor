using System.Globalization;
using CtsvEditor.Core.Editing;

namespace CtsvEditor.Core.Data;

public enum SortType
{
    /// <summary>Numbers if every non-empty cell in the column is a number, dates if every one is a date, otherwise text.</summary>
    Auto,
    Text,
    Number,
    Date,
}

/// <summary>One level of a sort: which column, which direction, and how to compare.</summary>
public sealed record SortLevel(int Column, bool Descending = false, SortType Type = SortType.Auto);

/// <summary>
/// Sorts the data rows (never the column-title row) by one or more columns, as an undoable change.
/// Empty cells always go last. Rows that compare equal keep their current order (stable sort).
/// Cells that don't parse as the column's type (e.g. "n/a" in a Number sort) go after the ones that do.
/// </summary>
public sealed class SortRowsCommand : IEditCommand
{
    private readonly CsvRow[] _before;
    private readonly CsvRow[] _after;

    private SortRowsCommand(string name, CsvRow[] before, CsvRow[] after, IReadOnlyList<SortType> resolvedTypes)
    {
        Name = name;
        _before = before;
        _after = after;
        ResolvedTypes = resolvedTypes;
    }

    public string Name { get; }
    public EditKind Kind => EditKind.RowOrder;
    public IReadOnlyList<CsvRow> AffectedRows => [];

    /// <summary>The comparison actually used for each key (Auto resolved to Text, Number or Date).</summary>
    public IReadOnlyList<SortType> ResolvedTypes { get; }

    /// <summary>Builds the sort. Returns null if the rows are already in that order.</summary>
    public static SortRowsCommand? Create(CsvDocument doc, IReadOnlyList<SortLevel> keys)
    {
        if (keys.Count == 0) throw new ArgumentException("At least one sort key is needed.", nameof(keys));
        var rows = doc.Rows;
        int n = rows.Count;

        var levels = keys.Select(k => Level.Build(rows, k)).ToArray();
        var order = new int[n];
        for (int i = 0; i < n; i++) order[i] = i;
        Array.Sort(order, (a, b) =>
        {
            foreach (var level in levels)
            {
                int c = level.Compare(a, b);
                if (c != 0) return c;
            }
            return a.CompareTo(b);   // stable
        });

        bool changed = false;
        for (int i = 0; i < n && !changed; i++) changed = order[i] != i;
        if (!changed) return null;

        var before = rows.ToArray();
        var after = Array.ConvertAll(order, i => before[i]);
        string columns = string.Join(", ", keys.Select(k => Title(doc, k.Column)));
        return new SortRowsCommand($"Sort by {columns}", before, after, levels.Select(l => l.Type).ToArray());
    }

    private static string Title(CsvDocument doc, int column)
    {
        var t = doc.TitleRow[column];
        return string.IsNullOrWhiteSpace(t) ? ColumnNames.Letter(column) : t;
    }

    public void Apply(CsvDocument doc) => Replace(doc.Rows, _after);
    public void Revert(CsvDocument doc) => Replace(doc.Rows, _before);

    private static void Replace(List<CsvRow> rows, CsvRow[] order)
    {
        rows.Clear();
        rows.AddRange(order);
    }

    /// <summary>Detects whether a column holds numbers, dates or text.</summary>
    public static SortType DetectType(IReadOnlyList<CsvRow> rows, int column)
    {
        bool allNumbers = true, allDates = true, any = false;
        foreach (var row in rows)
        {
            var v = row[column];
            if (v.Length == 0 || string.IsNullOrWhiteSpace(v)) continue;
            any = true;
            if (allNumbers && !ValueParsing.TryParseNumber(v, out _)) allNumbers = false;
            if (allDates && !ValueParsing.TryParseDate(v, out _)) allDates = false;
            if (!allNumbers && !allDates) return SortType.Text;
        }
        if (!any) return SortType.Text;
        return allNumbers ? SortType.Number : allDates ? SortType.Date : SortType.Text;
    }

    /// <summary>Pre-computed sort keys for one column, so each row's text is parsed only once.</summary>
    private sealed class Level
    {
        private static readonly CompareInfo Culture = CultureInfo.CurrentCulture.CompareInfo;

        private string[] _text = [];
        private double[] _numbers = [];
        private byte[] _rank = [];   // 0 = has a value of the type, 1 = text that isn't the type, 2 = empty
        private int _sign;
        public SortType Type { get; private set; }

        public static Level Build(IReadOnlyList<CsvRow> rows, SortLevel key)
        {
            var type = key.Type == SortType.Auto ? DetectType(rows, key.Column) : key.Type;
            int n = rows.Count;
            var level = new Level { Type = type, _sign = key.Descending ? -1 : 1, _rank = new byte[n], _text = new string[n] };
            if (type != SortType.Text) level._numbers = new double[n];

            for (int i = 0; i < n; i++)
            {
                var v = rows[i][key.Column];
                level._text[i] = v;
                if (string.IsNullOrWhiteSpace(v)) { level._rank[i] = 2; continue; }
                if (type == SortType.Number)
                {
                    if (ValueParsing.TryParseNumber(v, out var d)) level._numbers[i] = d;
                    else level._rank[i] = 1;
                }
                else if (type == SortType.Date)
                {
                    if (ValueParsing.TryParseDate(v, out var dt)) level._numbers[i] = dt.Ticks;
                    else level._rank[i] = 1;
                }
            }
            return level;
        }

        public int Compare(int a, int b)
        {
            int ra = _rank[a], rb = _rank[b];
            if (ra != rb) return ra.CompareTo(rb);   // empties (and non-matching text) last, in either direction
            if (ra == 2) return 0;
            if (ra == 0 && Type != SortType.Text) return _sign * _numbers[a].CompareTo(_numbers[b]);
            int c = Culture.Compare(_text[a], _text[b], CompareOptions.IgnoreCase);
            if (c == 0) c = string.CompareOrdinal(_text[a], _text[b]);
            return _sign * c;
        }
    }
}
