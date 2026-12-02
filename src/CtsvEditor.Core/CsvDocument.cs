using System.ComponentModel;
using System.Text;
using CtsvEditor.Core.Editing;

namespace CtsvEditor.Core;

/// <summary>
/// One row of cells. The indexer is what the grid binds to ("[0]", "[1]", ...). Cells are changed
/// only through edit commands (see <see cref="EditHistory"/>) so every change can be undone.
/// </summary>
public sealed class CsvRow : INotifyPropertyChanged
{
    private string[] _cells;
    private bool[]? _quoted;
    private bool _allQuoted;

    /// <param name="quoted">Which fields were quoted in the file (CSV only); may be shorter than
    /// <paramref name="cells"/> if the row was padded. Used to save untouched rows exactly as they were.</param>
    public CsvRow(string[] cells, bool[]? quoted = null)
    {
        _cells = cells;
        SetQuoted(quoted);
    }

    private void SetQuoted(bool[]? quoted)
    {
        _allQuoted = false;
        _quoted = null;
        if (quoted is { Length: > 0 } && Array.TrueForAll(quoted, q => q))
            _allQuoted = true;   // padded cells in an all-quoted row are quoted too
        else if (quoted is not null && Array.IndexOf(quoted, true) >= 0)
            _quoted = quoted;
    }

    /// <summary>
    /// Rearranges the row's columns: new column j takes old column <paramref name="sourceOf"/>[j], or, where that
    /// is -1, the next value from <paramref name="fill"/> (empty if there are no more), quoted as <paramref name="fillQuoted"/>
    /// says. Each value keeps its quoting, so untouched cells still save as they were. New empty cells in an all-quoted
    /// row are quoted too.
    /// </summary>
    internal void Rearrange(int[] sourceOf, IReadOnlyList<string>? fill = null, IReadOnlyList<bool>? fillQuoted = null)
    {
        var cells = new string[sourceOf.Length];
        var quoted = new bool[sourceOf.Length];
        int next = 0;
        for (int j = 0; j < sourceOf.Length; j++)
        {
            int src = sourceOf[j];
            if (src >= 0)
            {
                cells[j] = this[src];
                quoted[j] = IsQuoted(src);
            }
            else
            {
                cells[j] = fill is not null && next < fill.Count ? fill[next] : string.Empty;
                quoted[j] = fillQuoted is not null && next < fillQuoted.Count ? fillQuoted[next] : _allQuoted;
                next++;
            }
        }
        _cells = cells;
        SetQuoted(quoted);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public int Count => _cells.Length;

    public IReadOnlyList<string> Cells => _cells;

    public string this[int column] => (uint)column < (uint)_cells.Length ? _cells[column] : string.Empty;

    /// <summary>Whether this field was wrapped in quotes in the original CSV file.</summary>
    public bool IsQuoted(int column) =>
        _allQuoted || (_quoted is not null && (uint)column < (uint)_quoted.Length && _quoted[column]);

    internal void SetCell(int column, string value)
    {
        if (_cells[column] == value) return;
        _cells[column] = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
    }
}

/// <summary>A loaded CSV or TSV file: the column-title row (R3a), the data rows, and how the file was stored.</summary>
public sealed class CsvDocument
{
    private EditHistory? _history;

    public required string FilePath { get; set; }
    public required FileFormat Format { get; init; }
    public required TextEncoding Encoding { get; set; }
    public required LineEnding LineEnding { get; init; }

    /// <summary>Line break written between rows.</summary>
    public string LineBreak { get; init; } = "\r\n";

    public bool EndsWithLineBreak { get; init; }
    public int TrailingBlankLines { get; init; }

    /// <summary>The file's first row, shown as the column titles. Empty if the file is empty.</summary>
    public required CsvRow TitleRow { get; init; }

    /// <summary>All rows after the first, in display order.</summary>
    public required List<CsvRow> Rows { get; init; }

    /// <summary>Number of columns. Every row, including the title row, has exactly this many cells.</summary>
    public int ColumnCount { get; internal set; }

    /// <summary>True for a document made with File → New that hasn't been saved yet: it has no file on disk,
    /// and <see cref="FilePath"/> is just its name ("Untitled 1.csv"). Save asks where to save it.</summary>
    public bool IsNew { get; set; }

    /// <summary>Set if some rows had a different column count and were repaired (R2).</summary>
    public RaggedRowReport? RaggedRows { get; init; }

    /// <summary>Line on which a quoted cell was never closed, if any.</summary>
    public int? UnclosedQuoteLine { get; init; }

    /// <summary>True while the padding added at load time (R2) hasn't been saved yet.</summary>
    public bool HasUnsavedRepair { get; set; }

    /// <summary>Undo/redo history for this document.</summary>
    public EditHistory History => _history ??= new EditHistory(this);

    /// <summary>True when the document differs from the file on disk.</summary>
    public bool IsDirty => HasUnsavedRepair || !History.IsAtSavePoint;

    public string FileName => Path.GetFileName(FilePath);

    /// <summary>Marks the current state as saved.</summary>
    public void MarkSaved()
    {
        HasUnsavedRepair = false;
        History.MarkSaved();
    }

    /// <summary>
    /// A new, empty document (File → New): a blank title row and <paramref name="rows"/> blank data rows,
    /// <paramref name="columns"/> wide. UTF-8 without a byte-order mark and Windows line breaks.
    /// </summary>
    public static CsvDocument CreateBlank(string name, FileFormat format, int columns, int rows)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(columns, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(rows);
        static string[] Blank(int n) => Enumerable.Repeat(string.Empty, n).ToArray();
        return new CsvDocument
        {
            FilePath = name,
            IsNew = true,
            Format = format,
            Encoding = new TextEncoding(EncodingChoices.Utf8, HasBom: false, BomLength: 0),
            LineEnding = LineEnding.CrLf,
            LineBreak = "\r\n",
            EndsWithLineBreak = true,
            TitleRow = new CsvRow(Blank(columns)),
            Rows = Enumerable.Range(0, rows).Select(_ => new CsvRow(Blank(columns))).ToList(),
            ColumnCount = columns,
        };
    }

    public static CsvDocument FromParse(string path, FileFormat format, TextEncoding encoding, ParseResult parse)
    {
        var cells = new List<string[]>(parse.Rows.Count);
        var lines = new int[parse.Rows.Count];
        for (int i = 0; i < parse.Rows.Count; i++)
        {
            cells.Add(parse.Rows[i].Cells);
            lines[i] = parse.Rows[i].StartLine;
        }

        var report = RaggedRowRepair.Repair(cells, lines);
        int columns = cells.Count == 0 ? 0 : cells.Max(r => r.Length);

        var rows = new List<CsvRow>(Math.Max(0, cells.Count - 1));
        for (int i = 1; i < cells.Count; i++) rows.Add(new CsvRow(cells[i], parse.Rows[i].Quoted));

        return new CsvDocument
        {
            FilePath = path,
            Format = format,
            Encoding = encoding,
            LineEnding = parse.LineEnding,
            LineBreak = parse.LineBreak,
            EndsWithLineBreak = parse.EndsWithLineBreak,
            TrailingBlankLines = parse.TrailingBlankLines,
            TitleRow = cells.Count > 0 ? new CsvRow(cells[0], parse.Rows[0].Quoted) : new CsvRow([]),
            Rows = rows,
            ColumnCount = columns,
            RaggedRows = report,
            UnclosedQuoteLine = parse.UnclosedQuoteLine,
            HasUnsavedRepair = report is { PaddedRowCount: > 0 },
        };
    }
}

public static class DocumentLoader
{
    /// <summary>
    /// Loads a .csv or .tsv file. Throws <see cref="UnsupportedFileTypeException"/> for other extensions (R1).
    /// Pass <paramref name="encoding"/> to override detection. <paramref name="fallback"/> is used for files
    /// without a byte-order mark that aren't valid UTF-8 (Windows-1252 if not given).
    /// </summary>
    public static CsvDocument Load(string path, Encoding? encoding = null, Encoding? fallback = null)
    {
        var format = FileFormats.FromPath(path) ?? throw new UnsupportedFileTypeException(path);

        byte[] bytes;
        // Share read/write so files open in Excel or another editor can still be read.
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            bytes = new byte[fs.Length];
            fs.ReadExactly(bytes);
        }

        var enc = encoding is null ? TextEncodingDetector.Detect(bytes, fallback) : TextEncodingDetector.ForChoice(bytes, encoding);
        string text = enc.Encoding.GetString(bytes, enc.BomLength, bytes.Length - enc.BomLength);
        var parse = DelimitedParser.Parse(text, format);
        return CsvDocument.FromParse(path, format, enc, parse);
    }
}

public static class ColumnNames
{
    /// <summary>Spreadsheet-style column letters: 0 → A, 25 → Z, 26 → AA.</summary>
    public static string Letter(int index)
    {
        var sb = new StringBuilder();
        for (int n = index + 1; n > 0; n = (n - 1) / 26)
            sb.Insert(0, (char)('A' + (n - 1) % 26));
        return sb.ToString();
    }
}
