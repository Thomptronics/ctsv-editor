using System.Text;
using CtsvEditor.Core.Editing;

namespace CtsvEditor.Core.Writing;

/// <summary>A cell, by grid position: RowIndex 0 is the column-title row, 1.. are data rows.</summary>
public sealed record CellRef(int RowIndex, int Column)
{
    public string Describe() =>
        $"{(RowIndex == 0 ? "Title row" : $"Row {RowIndex:N0}")}, column {ColumnNames.Letter(Column)}";
}

/// <summary>
/// Writes a document as CSV or TSV.
/// <list type="bullet">
/// <item>CSV → CSV: fields keep their original quoting; a field is also quoted if its value needs it
/// (contains a comma, quote or line break). Untouched rows come out byte-identical.</item>
/// <item>TSV → TSV and CSV → TSV (R9): values are written as-is, joined by tabs, with no quotes.</item>
/// <item>TSV → CSV (R10): every field is wrapped in quotes with inner quotes doubled, unless it is
/// already a properly quoted field.</item>
/// </list>
/// </summary>
public static class DocumentWriter
{
    public static void Write(CsvDocument doc, TextWriter writer, FileFormat target)
    {
        bool quoteAll = target == FileFormat.Csv && doc.Format == FileFormat.Tsv;
        string lineBreak = doc.LineBreak;
        bool any = false;

        foreach (var row in AllRows(doc))
        {
            if (any) writer.Write(lineBreak);
            any = true;
            WriteRow(writer, row, target, quoteAll);
        }

        if (!any) return;
        if (doc.EndsWithLineBreak) writer.Write(lineBreak);
        for (int i = 0; i < doc.TrailingBlankLines; i++) writer.Write(lineBreak);
    }

    public static string WriteToString(CsvDocument doc, FileFormat target)
    {
        var sw = new StringWriter();
        Write(doc, sw, target);
        return sw.ToString();
    }

    /// <summary>
    /// Saves to <paramref name="path"/> in <paramref name="target"/> format using the document's encoding
    /// (or <paramref name="encoding"/>). Writes a temporary file first and then replaces the target,
    /// so a failed save never leaves a half-written file.
    /// Throws <see cref="EncoderFallbackException"/> if the encoding can't store some characters.
    /// </summary>
    public static void Save(CsvDocument doc, string path, FileFormat target, TextEncoding? encoding = null)
    {
        encoding ??= doc.Encoding;
        string fullPath = Path.GetFullPath(path);
        string dir = Path.GetDirectoryName(fullPath)!;
        string temp = Path.Combine(dir, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                if (encoding.HasBom) fs.Write(TextEncodingDetector.Bom(encoding.Encoding));
                using var writer = new StreamWriter(fs, TextEncodingDetector.StrictForWriting(encoding.Encoding), 1 << 16);
                Write(doc, writer, target);
            }

            if (File.Exists(fullPath)) File.Replace(temp, fullPath, destinationBackupFileName: null);
            else File.Move(temp, fullPath);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    private static IEnumerable<CsvRow> AllRows(CsvDocument doc)
    {
        if (doc.TitleRow.Count > 0 || doc.Rows.Count > 0) yield return doc.TitleRow;
        foreach (var r in doc.Rows) yield return r;
    }

    private static void WriteRow(TextWriter w, CsvRow row, FileFormat target, bool quoteAll)
    {
        for (int c = 0; c < row.Count; c++)
        {
            if (c > 0) w.Write(target == FileFormat.Csv ? ',' : '\t');
            string value = row[c];

            if (target == FileFormat.Tsv)
            {
                w.Write(value);
            }
            else if (quoteAll)
            {
                if (IsQuotedCsvField(value)) w.Write(value);
                else WriteQuoted(w, value);
            }
            else if (row.IsQuoted(c) || NeedsQuotes(value))
            {
                WriteQuoted(w, value);
            }
            else
            {
                w.Write(value);
            }
        }
    }

    private static bool NeedsQuotes(string value) => value.AsSpan().IndexOfAny(",\"\r\n") >= 0;

    private static void WriteQuoted(TextWriter w, string value)
    {
        w.Write('"');
        w.Write(value.Contains('"') ? value.Replace("\"", "\"\"") : value);
        w.Write('"');
    }

    /// <summary>
    /// True if the value is already a valid quoted CSV field: "..." with every inner quote doubled.
    /// Used for R10 ("add quotes ... if they don't already have them").
    /// </summary>
    public static bool IsQuotedCsvField(string value)
    {
        if (value.Length < 2 || value[0] != '"' || value[^1] != '"') return false;
        for (int i = 1; i < value.Length - 1; i++)
        {
            if (value[i] != '"') continue;
            if (i + 1 < value.Length - 1 && value[i + 1] == '"') i++;
            else return false;
        }
        return true;
    }
}

/// <summary>R11: tabs and line breaks inside cells would break a TSV file.</summary>
public static class TsvSafety
{
    public static bool BreaksTsv(string value) => value.AsSpan().IndexOfAny("\t\r\n") >= 0;

    /// <summary>All cells whose value contains a tab or line break, in grid order.</summary>
    public static List<CellRef> FindProblemCells(CsvDocument doc)
    {
        var result = new List<CellRef>();
        Scan(doc.TitleRow, 0);
        for (int i = 0; i < doc.Rows.Count; i++) Scan(doc.Rows[i], i + 1);
        return result;

        void Scan(CsvRow row, int rowIndex)
        {
            for (int c = 0; c < row.Count; c++)
                if (BreaksTsv(row[c])) result.Add(new CellRef(rowIndex, c));
        }
    }

    /// <summary>An undoable command that replaces each tab or line break in those cells with a space.</summary>
    public static EditCellsCommand? CreateReplaceCommand(CsvDocument doc)
    {
        var changes = new List<(CsvRow, int, string)>();
        foreach (var row in doc.Rows.Prepend(doc.TitleRow))
            for (int c = 0; c < row.Count; c++)
                if (BreaksTsv(row[c])) changes.Add((row, c, ReplaceWithSpaces(row[c])));
        return EditCellsCommand.Create(doc, "Replace Tabs and Line Breaks", changes);
    }

    public static string ReplaceWithSpaces(string value)
    {
        var sb = new StringBuilder(value.Length);
        for (int i = 0; i < value.Length; i++)
        {
            char ch = value[i];
            if (ch == '\r' && i + 1 < value.Length && value[i + 1] == '\n') i++;   // CRLF → one space
            sb.Append(ch is '\t' or '\r' or '\n' ? ' ' : ch);
        }
        return sb.ToString();
    }
}
