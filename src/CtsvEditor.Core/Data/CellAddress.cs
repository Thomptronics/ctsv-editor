using System.Text.RegularExpressions;

namespace CtsvEditor.Core.Data;

/// <summary>Parses what the user types into Go To.</summary>
public static partial class CellAddress
{
    /// <summary>
    /// Accepts a row number ("120"), a column ("C" or a column title such as "City"),
    /// or both ("C120", "120 C", "120, City"). Row numbers are data-row numbers as shown in the grid.
    /// </summary>
    /// <param name="row">1-based data row number, or null if none was given.</param>
    /// <param name="column">0-based column index, or null if none was given.</param>
    public static bool TryParse(string input, int columnCount, IReadOnlyList<string> titles, out int? row, out int? column)
    {
        row = null;
        column = null;
        var s = input.Trim();
        if (s.Length == 0) return false;

        if (int.TryParse(s.Replace(",", "").Replace(" ", ""), out int onlyRow) && !s.Contains(' ') && !HasSeparatorComma(s))
        {
            row = onlyRow;
            return onlyRow >= 1;
        }

        var cellRef = CellRefPattern().Match(s);   // C120
        if (cellRef.Success && TryColumn(cellRef.Groups[1].Value, columnCount, titles, out int c1) &&
            int.TryParse(cellRef.Groups[2].Value, out int r1) && r1 >= 1)
        {
            row = r1;
            column = c1;
            return true;
        }

        var parts = s.Split([',', ';', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 1 && s.Contains(' '))
        {
            // "120 City" or "City 120" — split at the first or last space next to a number.
            int sp = s.IndexOf(' ');
            int last = s.LastIndexOf(' ');
            if (int.TryParse(s[..sp], out _)) parts = [s[..sp], s[(sp + 1)..].Trim()];
            else if (int.TryParse(s[(last + 1)..], out _)) parts = [s[..last].Trim(), s[(last + 1)..]];
        }

        if (parts.Length == 1)
        {
            if (!TryColumn(parts[0], columnCount, titles, out int c)) return false;
            column = c;
            return true;
        }

        if (parts.Length != 2) return false;
        foreach (var part in parts)
        {
            if (row is null && int.TryParse(part, out int r) && r >= 1) row = r;
            else if (column is null && TryColumn(part, columnCount, titles, out int c)) column = c;
            else return false;
        }
        return row is not null && column is not null;
    }

    private static bool HasSeparatorComma(string s) => s.Contains(',') && !ThousandsPattern().IsMatch(s);

    private static bool TryColumn(string text, int columnCount, IReadOnlyList<string> titles, out int column)
    {
        column = -1;
        var t = text.Trim();
        if (t.Length == 0) return false;

        if (LettersPattern().IsMatch(t))
        {
            int index = 0;
            foreach (char ch in t.ToUpperInvariant())
            {
                index = index * 26 + (ch - 'A' + 1);
                if (index > columnCount) break;
            }
            if (index >= 1 && index <= columnCount)
            {
                column = index - 1;
                return true;
            }
        }

        for (int i = 0; i < titles.Count && i < columnCount; i++)
        {
            if (string.Equals(titles[i].Trim(), t, StringComparison.CurrentCultureIgnoreCase))
            {
                column = i;
                return true;
            }
        }
        return false;
    }

    [GeneratedRegex(@"^([A-Za-z]{1,3})\s*([0-9][0-9,]*)$")]
    private static partial Regex CellRefPattern();

    [GeneratedRegex(@"^[A-Za-z]{1,3}$")]
    private static partial Regex LettersPattern();

    [GeneratedRegex(@"^\d{1,3}(,\d{3})+$")]
    private static partial Regex ThousandsPattern();
}
