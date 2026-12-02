using System.Globalization;

namespace CtsvEditor.Core.Data;

/// <summary>Quick figures for the selected cells, shown in the status bar.</summary>
public sealed record SelectionStats(int Cells, int NonEmpty, int Distinct, int Numbers, double Sum, double Min, double Max)
{
    public double Average => Numbers == 0 ? 0 : Sum / Numbers;

    public static SelectionStats Compute(IEnumerable<string> values)
    {
        int cells = 0, nonEmpty = 0, numbers = 0;
        double sum = 0, min = double.MaxValue, max = double.MinValue;
        var distinct = new HashSet<string>(StringComparer.Ordinal);
        foreach (var v in values)
        {
            cells++;
            if (string.IsNullOrWhiteSpace(v)) continue;
            nonEmpty++;
            distinct.Add(v);
            if (ValueParsing.TryParseNumber(v, out var d))
            {
                numbers++;
                sum += d;
                if (d < min) min = d;
                if (d > max) max = d;
            }
        }
        return new SelectionStats(cells, nonEmpty, distinct.Count, numbers, sum, numbers == 0 ? 0 : min, numbers == 0 ? 0 : max);
    }

    /// <summary>e.g. "Count: 12   Distinct: 9   Sum: 1,234.5   Average: 102.88   Min: 3   Max: 410".</summary>
    public string Format()
    {
        var parts = new List<string> { $"Count: {NonEmpty:N0}", $"Distinct: {Distinct:N0}" };
        if (Numbers > 0)
        {
            parts.Add($"Sum: {Num(Sum)}");
            parts.Add($"Average: {Num(Average)}");
            parts.Add($"Min: {Num(Min)}");
            parts.Add($"Max: {Num(Max)}");
        }
        return string.Join("    ", parts);
    }

    private static string Num(double d) =>
        Math.Abs(d) >= 1e15 || (d != 0 && Math.Abs(d) < 1e-4)
            ? d.ToString("G6", CultureInfo.CurrentCulture)
            : d.ToString("#,##0.####", CultureInfo.CurrentCulture);
}
