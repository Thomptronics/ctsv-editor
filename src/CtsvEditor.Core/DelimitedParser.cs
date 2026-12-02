using System.Text;

namespace CtsvEditor.Core;

public enum LineEnding
{
    None,
    CrLf,
    Lf,
    Cr,
    Mixed,
}

public static class LineEndings
{
    public static string DisplayName(this LineEnding e) => e switch
    {
        LineEnding.CrLf => "CRLF (Windows)",
        LineEnding.Lf => "LF (Unix)",
        LineEnding.Cr => "CR (old Mac)",
        LineEnding.Mixed => "Mixed",
        _ => "None",
    };
}

/// <summary>One row as read from the file, before any repair.</summary>
public readonly record struct ParsedRow(string[] Cells, int StartLine);

public sealed class ParseResult
{
    public List<ParsedRow> Rows { get; } = [];

    /// <summary>Line endings between rows (not counting line breaks inside quoted cells).</summary>
    public LineEnding LineEnding { get; internal set; }

    /// <summary>Whether the last row was followed by a line break.</summary>
    public bool EndsWithLineBreak { get; internal set; }

    /// <summary>Number of blank lines after the last row that were dropped (kept for faithful saving later).</summary>
    public int TrailingBlankLines { get; internal set; }

    /// <summary>Line on which a quoted cell started but never closed, if any.</summary>
    public int? UnclosedQuoteLine { get; internal set; }
}

/// <summary>
/// Reads CSV (RFC 4180: quoted fields may contain delimiters, line breaks and doubled quotes)
/// and TSV (every field taken literally, split on tabs). Malformed input never throws.
/// </summary>
public static class DelimitedParser
{
    private enum State { FieldStart, Unquoted, Quoted, AfterQuote }

    public static ParseResult Parse(string text, FileFormat format) =>
        Parse(text, format.Delimiter(), format.UsesQuotes());

    public static ParseResult Parse(string text, char delimiter, bool honorQuotes)
    {
        var result = new ParseResult();
        var cells = new List<string>();
        var field = new StringBuilder();
        int crlf = 0, lf = 0, cr = 0;
        int line = 1, rowStartLine = 1;
        var state = State.FieldStart;
        int n = text.Length;

        for (int i = 0; i < n; i++)
        {
            char c = text[i];

            if (state == State.Quoted)
            {
                if (c == '"')
                {
                    if (i + 1 < n && text[i + 1] == '"') { field.Append('"'); i++; }
                    else state = State.AfterQuote;
                }
                else
                {
                    field.Append(c);
                    if (c == '\n' || (c == '\r' && !(i + 1 < n && text[i + 1] == '\n'))) line++;
                }
                continue;
            }

            if (c == delimiter)
            {
                cells.Add(field.ToString());
                field.Clear();
                state = State.FieldStart;
            }
            else if (c == '\r' || c == '\n')
            {
                if (c == '\r' && i + 1 < n && text[i + 1] == '\n') { crlf++; i++; }
                else if (c == '\r') cr++;
                else lf++;

                cells.Add(field.ToString());
                field.Clear();
                result.Rows.Add(new ParsedRow([.. cells], rowStartLine));
                cells.Clear();
                line++;
                rowStartLine = line;
                state = State.FieldStart;
            }
            else if (state == State.FieldStart && honorQuotes && c == '"')
            {
                state = State.Quoted;
            }
            else
            {
                // Includes stray characters after a closing quote, which are kept rather than lost.
                field.Append(c);
                if (state == State.FieldStart) state = State.Unquoted;
            }
        }

        if (state == State.Quoted) result.UnclosedQuoteLine = rowStartLine;

        bool pendingRow = state != State.FieldStart || cells.Count > 0 || field.Length > 0;
        if (pendingRow)
        {
            cells.Add(field.ToString());
            result.Rows.Add(new ParsedRow([.. cells], rowStartLine));
        }
        result.EndsWithLineBreak = !pendingRow && result.Rows.Count > 0;

        // Blank lines at the very end of a file are not data rows.
        while (result.Rows.Count > 0 && IsBlank(result.Rows[^1]))
        {
            result.Rows.RemoveAt(result.Rows.Count - 1);
            result.TrailingBlankLines++;
        }

        int kinds = (crlf > 0 ? 1 : 0) + (lf > 0 ? 1 : 0) + (cr > 0 ? 1 : 0);
        result.LineEnding = kinds switch
        {
            0 => LineEnding.None,
            > 1 => LineEnding.Mixed,
            _ => crlf > 0 ? LineEnding.CrLf : lf > 0 ? LineEnding.Lf : LineEnding.Cr,
        };
        return result;
    }

    private static bool IsBlank(ParsedRow row) => row.Cells.Length == 1 && row.Cells[0].Length == 0;
}
