using System.Globalization;

namespace CtsvEditor.Core.Data;

/// <summary>Reads numbers and dates out of cell text, for sorting and selection stats.</summary>
public static class ValueParsing
{
    private const NumberStyles NumberStyle = NumberStyles.Float | NumberStyles.AllowThousands;

    private static readonly string[] IsoDateFormats =
    [
        "yyyy-MM-dd", "yyyy-MM-ddTHH:mm", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss",
        "yyyy-MM-ddTHH:mm:ssK", "yyyy-MM-ddTHH:mm:ss.FFFFFFFK", "yyyy/MM/dd",
    ];

    /// <summary>
    /// Parses numbers like "42", "-3.5", "1,234.56", "1e6", "$12.50", "(7)" (negative) and "15%" (as 15).
    /// Uses the current culture's separators, then the invariant culture.
    /// </summary>
    public static bool TryParseNumber(string text, out double value)
    {
        var s = text.AsSpan().Trim();
        value = 0;
        if (s.IsEmpty) return false;

        bool negative = false;
        if (s.Length > 2 && s[0] == '(' && s[^1] == ')') { negative = true; s = s[1..^1].Trim(); }
        if (s.Length > 1 && s[^1] == '%') s = s[..^1].TrimEnd();
        var currency = CultureInfo.CurrentCulture.NumberFormat.CurrencySymbol.AsSpan();
        if (s.StartsWith("$") || (!currency.IsEmpty && s.StartsWith(currency)))
            s = s[(s[0] == '$' ? 1 : currency.Length)..].TrimStart();
        else if (s.Length > 1 && (s[0] == '-' || s[0] == '+') && (s[1] == '$' || s[1..].StartsWith(currency)))
        {
            negative ^= s[0] == '-';
            s = s[1..];
            s = s[(s[0] == '$' ? 1 : currency.Length)..].TrimStart();
        }

        if (!double.TryParse(s, NumberStyle, CultureInfo.CurrentCulture, out value) &&
            !double.TryParse(s, NumberStyle, CultureInfo.InvariantCulture, out value))
            return false;
        if (double.IsNaN(value) || double.IsInfinity(value)) return false;
        if (negative) value = -value;
        return true;
    }

    /// <summary>Parses ISO dates (2024-01-31, 2024-01-31T10:00) and dates in the current culture's format.</summary>
    public static bool TryParseDate(string text, out DateTime value)
    {
        var s = text.Trim();
        value = default;
        if (s.Length < 6 || !s.Any(char.IsDigit)) return false;   // avoid matching bare words/numbers
        if (DateTime.TryParseExact(s, IsoDateFormats, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out value))
            return true;
        // Plain numbers ("2024", "12.5") parse as dates in some cultures; they're numbers, not dates.
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) return false;
        return DateTime.TryParse(s, CultureInfo.CurrentCulture, DateTimeStyles.AllowWhiteSpaces, out value);
    }
}
