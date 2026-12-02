using System.ComponentModel;
using System.Text;

namespace CtsvEditor.Core;

/// <summary>One row of cells. The indexer is what the grid binds to ("[0]", "[1]", ...).</summary>
public sealed class CsvRow(string[] cells) : INotifyPropertyChanged
{
    private string[] _cells = cells;

    public event PropertyChangedEventHandler? PropertyChanged;

    public int Count => _cells.Length;

    public IReadOnlyList<string> Cells => _cells;

    public string this[int column]
    {
        get => (uint)column < (uint)_cells.Length ? _cells[column] : string.Empty;
        set
        {
            if (_cells[column] == value) return;
            _cells[column] = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        }
    }
}

/// <summary>A loaded CSV or TSV file: the column-title row (R3a), the data rows, and how the file was stored.</summary>
public sealed class CsvDocument
{
    public required string FilePath { get; init; }
    public required FileFormat Format { get; init; }
    public required TextEncoding Encoding { get; init; }
    public required LineEnding LineEnding { get; init; }
    public bool EndsWithLineBreak { get; init; }
    public int TrailingBlankLines { get; init; }

    /// <summary>The file's first row, shown as the column titles. Empty if the file is empty.</summary>
    public required CsvRow TitleRow { get; init; }

    /// <summary>All rows after the first.</summary>
    public required List<CsvRow> Rows { get; init; }

    public required int ColumnCount { get; init; }

    /// <summary>Set if some rows had a different column count and were repaired (R2).</summary>
    public RaggedRowReport? RaggedRows { get; init; }

    /// <summary>Line on which a quoted cell was never closed, if any.</summary>
    public int? UnclosedQuoteLine { get; init; }

    /// <summary>True when the document differs from the file. Padding ragged rows counts as a change.</summary>
    public bool IsDirty { get; set; }

    public string FileName => Path.GetFileName(FilePath);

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
        for (int i = 1; i < cells.Count; i++) rows.Add(new CsvRow(cells[i]));

        return new CsvDocument
        {
            FilePath = path,
            Format = format,
            Encoding = encoding,
            LineEnding = parse.LineEnding,
            EndsWithLineBreak = parse.EndsWithLineBreak,
            TrailingBlankLines = parse.TrailingBlankLines,
            TitleRow = new CsvRow(cells.Count > 0 ? cells[0] : []),
            Rows = rows,
            ColumnCount = columns,
            RaggedRows = report,
            UnclosedQuoteLine = parse.UnclosedQuoteLine,
            IsDirty = report is { PaddedRowCount: > 0 },
        };
    }
}

public static class DocumentLoader
{
    /// <summary>
    /// Loads a .csv or .tsv file. Throws <see cref="UnsupportedFileTypeException"/> for other extensions (R1).
    /// Pass <paramref name="encoding"/> to override detection.
    /// </summary>
    public static CsvDocument Load(string path, Encoding? encoding = null)
    {
        var format = FileFormats.FromPath(path) ?? throw new UnsupportedFileTypeException(path);

        byte[] bytes;
        // Share read/write so files open in Excel or another editor can still be read.
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            bytes = new byte[fs.Length];
            fs.ReadExactly(bytes);
        }

        var enc = encoding is null ? TextEncodingDetector.Detect(bytes) : TextEncodingDetector.ForChoice(bytes, encoding);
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
