namespace CtsvEditor.Core.Data;

public enum FilterCondition
{
    Contains,
    DoesNotContain,
    EqualTo,
    NotEqualTo,
    StartsWith,
    EndsWith,
    IsEmpty,
    IsNotEmpty,
}

/// <summary>A condition on one column. Filters only hide rows from view; they never change the file.</summary>
public sealed record ColumnFilter(int Column, FilterCondition Condition, string Value = "", bool MatchCase = false)
{
    public static bool NeedsValue(FilterCondition c) => c is not (FilterCondition.IsEmpty or FilterCondition.IsNotEmpty);

    public static string ConditionName(FilterCondition c) => c switch
    {
        FilterCondition.Contains => "contains",
        FilterCondition.DoesNotContain => "does not contain",
        FilterCondition.EqualTo => "equals",
        FilterCondition.NotEqualTo => "does not equal",
        FilterCondition.StartsWith => "starts with",
        FilterCondition.EndsWith => "ends with",
        FilterCondition.IsEmpty => "is empty",
        FilterCondition.IsNotEmpty => "is not empty",
        _ => c.ToString(),
    };

    public bool IsMatch(CsvRow row)
    {
        var cell = row[Column];
        var cmp = MatchCase ? StringComparison.Ordinal : StringComparison.CurrentCultureIgnoreCase;
        return Condition switch
        {
            FilterCondition.Contains => cell.Contains(Value, cmp),
            FilterCondition.DoesNotContain => !cell.Contains(Value, cmp),
            FilterCondition.EqualTo => string.Equals(cell, Value, cmp),
            FilterCondition.NotEqualTo => !string.Equals(cell, Value, cmp),
            FilterCondition.StartsWith => cell.StartsWith(Value, cmp),
            FilterCondition.EndsWith => cell.EndsWith(Value, cmp),
            FilterCondition.IsEmpty => string.IsNullOrWhiteSpace(cell),
            FilterCondition.IsNotEmpty => !string.IsNullOrWhiteSpace(cell),
            _ => true,
        };
    }

    public string Describe() =>
        NeedsValue(Condition)
            ? $"{ConditionName(Condition)} \"{Value}\"{(MatchCase ? " (match case)" : "")}"
            : ConditionName(Condition);
}

public static class RowFilter
{
    /// <summary>The data rows that pass every filter (rows must match all of them), or null when there are no filters.</summary>
    public static HashSet<CsvRow>? Apply(IReadOnlyList<CsvRow> rows, IReadOnlyCollection<ColumnFilter> filters)
    {
        if (filters.Count == 0) return null;
        var visible = new HashSet<CsvRow>(ReferenceEqualityComparer.Instance);
        foreach (var row in rows)
        {
            bool ok = true;
            foreach (var f in filters)
            {
                if (!f.IsMatch(row)) { ok = false; break; }
            }
            if (ok) visible.Add(row);
        }
        return visible;
    }
}
