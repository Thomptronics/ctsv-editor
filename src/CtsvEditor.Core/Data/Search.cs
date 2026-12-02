using System.Text.RegularExpressions;

namespace CtsvEditor.Core.Data;

/// <param name="Text">What to find. May be empty only with <paramref name="WholeCell"/> (finds empty cells).</param>
/// <param name="Column">Search only this column, or every column when null.</param>
public sealed record SearchOptions(string Text, bool MatchCase = false, bool WholeCell = false, bool UseRegex = false, int? Column = null);

/// <summary>Decides whether a cell matches a search, and does replacements in it. Searches the real cell text (not the ⏎ display).</summary>
public sealed class CellMatcher
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(2);
    private readonly Regex? _regex;
    private readonly StringComparison _comparison;

    /// <exception cref="ArgumentException">The search text is empty (without Whole cell) or not a valid regular expression.</exception>
    public CellMatcher(SearchOptions options)
    {
        Options = options;
        _comparison = options.MatchCase ? StringComparison.Ordinal : StringComparison.CurrentCultureIgnoreCase;

        if (options.Text.Length == 0 && !options.WholeCell)
            throw new ArgumentException("Enter something to find.");

        if (options.UseRegex)
        {
            var pattern = options.WholeCell ? $"^(?:{options.Text})$" : options.Text;
            var flags = RegexOptions.CultureInvariant | (options.MatchCase ? RegexOptions.None : RegexOptions.IgnoreCase);
            try
            {
                _regex = new Regex(pattern, flags, RegexTimeout);
            }
            catch (ArgumentException ex)
            {
                throw new ArgumentException($"That isn't a valid regular expression: {ex.Message}", ex);
            }
        }
    }

    public SearchOptions Options { get; }

    public bool IsMatch(string cell)
    {
        if (_regex is not null) return _regex.IsMatch(cell);
        return Options.WholeCell ? string.Equals(cell, Options.Text, _comparison) : cell.Contains(Options.Text, _comparison);
    }

    /// <summary>
    /// The cell's new value: every match in the cell is replaced (the whole cell, with Whole cell on).
    /// With regular expressions, $1, $2 … in <paramref name="replacement"/> insert captured groups.
    /// </summary>
    public string Replace(string cell, string replacement)
    {
        if (_regex is not null) return _regex.Replace(cell, replacement);
        if (Options.WholeCell) return IsMatch(cell) ? replacement : cell;
        return cell.Replace(Options.Text, replacement, _comparison);
    }
}
