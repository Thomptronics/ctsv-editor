using System.Globalization;
using CtsvEditor.Core;
using CtsvEditor.Core.Data;

namespace CtsvEditor.Core.Tests;

public class DataTests : IDisposable
{
    private readonly CultureInfo _savedCulture = CultureInfo.CurrentCulture;

    public DataTests() => CultureInfo.CurrentCulture = new CultureInfo("en-US");

    public void Dispose() => CultureInfo.CurrentCulture = _savedCulture;

    private static CsvDocument Doc(string text) =>
        CsvDocument.FromParse("t.csv", FileFormat.Csv, new TextEncoding(EncodingChoices.Utf8, false, 0),
            DelimitedParser.Parse(text, FileFormat.Csv));

    private static string Col(CsvDocument doc, int c) => string.Join("|", doc.Rows.Select(r => r[c]));

    // ----- Value parsing -----

    [Theory]
    [InlineData("42", 42)]
    [InlineData(" -3.5 ", -3.5)]
    [InlineData("1,234.56", 1234.56)]
    [InlineData("1e3", 1000)]
    [InlineData("$12.50", 12.5)]
    [InlineData("-$4", -4)]
    [InlineData("(7)", -7)]
    [InlineData("15%", 15)]
    public void Parses_numbers(string text, double expected)
    {
        Assert.True(ValueParsing.TryParseNumber(text, out var d));
        Assert.Equal(expected, d, 6);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("12abc")]
    [InlineData("NaN")]
    [InlineData("2024-01-05")]
    public void Rejects_non_numbers(string text) => Assert.False(ValueParsing.TryParseNumber(text, out _));

    [Theory]
    [InlineData("2024-01-05")]
    [InlineData("2024-01-05T13:45")]
    [InlineData("1/5/2024")]
    [InlineData("Jan 5, 2024")]
    public void Parses_dates(string text) => Assert.True(ValueParsing.TryParseDate(text, out _));

    [Theory]
    [InlineData("2024")]
    [InlineData("12.5")]
    [InlineData("hello")]
    [InlineData("")]
    public void Rejects_non_dates(string text) => Assert.False(ValueParsing.TryParseDate(text, out _));

    // ----- Sorting -----

    [Fact]
    public void Sorts_numbers_numerically_not_as_text()
    {
        var doc = Doc("n\n10\n9\n100\n-1\n");
        doc.History.Execute(SortRowsCommand.Create(doc, [new SortLevel(0)])!);
        Assert.Equal("-1|9|10|100", Col(doc, 0));
    }

    [Fact]
    public void Sorts_dates_chronologically()
    {
        var doc = Doc("d\n2024-03-01\n2023-12-31\n2024-01-15\n");
        var cmd = SortRowsCommand.Create(doc, [new SortLevel(0)])!;
        Assert.Equal(SortType.Date, cmd.ResolvedTypes[0]);
        doc.History.Execute(cmd);
        Assert.Equal("2023-12-31|2024-01-15|2024-03-01", Col(doc, 0));
    }

    [Fact]
    public void Sorts_text_ignoring_case_and_descending()
    {
        var doc = Doc("t\nbanana\nApple\ncherry\n");
        doc.History.Execute(SortRowsCommand.Create(doc, [new SortLevel(0, Descending: true)])!);
        Assert.Equal("cherry|banana|Apple", Col(doc, 0));
    }

    [Fact]
    public void Empty_cells_go_last_in_both_directions()
    {
        var doc = Doc("n\n2\n\n1\n3\n");
        doc.History.Execute(SortRowsCommand.Create(doc, [new SortLevel(0)])!);
        Assert.Equal("1|2|3|", Col(doc, 0));
        doc.History.Execute(SortRowsCommand.Create(doc, [new SortLevel(0, Descending: true)])!);
        Assert.Equal("3|2|1|", Col(doc, 0));
    }

    [Fact]
    public void Non_numbers_go_after_numbers_in_a_number_sort()
    {
        var doc = Doc("n\nn/a\n5\n2\n");
        doc.History.Execute(SortRowsCommand.Create(doc, [new SortLevel(0, Type: SortType.Number)])!);
        Assert.Equal("2|5|n/a", Col(doc, 0));
    }

    [Fact]
    public void Mixed_column_is_detected_as_text()
    {
        var doc = Doc("x\n5\nabc\n");
        Assert.Equal(SortType.Text, SortRowsCommand.DetectType(doc.Rows, 0));
    }

    [Fact]
    public void Multi_level_sort_is_stable()
    {
        var doc = Doc("city,name,id\nReno,Bo,1\nBoise,Al,2\nReno,Al,3\nBoise,Al,4\n");
        doc.History.Execute(SortRowsCommand.Create(doc, [new SortLevel(0), new SortLevel(1)])!);
        Assert.Equal("2|4|3|1", Col(doc, 2));   // Boise/Al (2,4 keep their order), Reno/Al, Reno/Bo
    }

    [Fact]
    public void Sort_undo_restores_order_and_title_row_is_untouched()
    {
        var doc = Doc("n\n3\n1\n2\n");
        var cmd = SortRowsCommand.Create(doc, [new SortLevel(0)])!;
        Assert.Equal("Sort by n", cmd.Name);
        doc.History.Execute(cmd);
        Assert.Equal("n", doc.TitleRow[0]);
        doc.History.Undo();
        Assert.Equal("3|1|2", Col(doc, 0));
    }

    [Fact]
    public void Already_sorted_gives_no_command()
    {
        var doc = Doc("n\n1\n2\n3\n");
        Assert.Null(SortRowsCommand.Create(doc, [new SortLevel(0)]));
    }

    [Fact]
    public void Sorting_a_large_document_is_fast()
    {
        var text = "id,v\n" + string.Concat(Enumerable.Range(0, 300_000).Select(i => $"{(i * 7919L) % 300_000},x\n"));
        var doc = Doc(text);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        doc.History.Execute(SortRowsCommand.Create(doc, [new SortLevel(0)])!);
        Assert.True(sw.ElapsedMilliseconds < 3000, $"took {sw.ElapsedMilliseconds} ms");
        Assert.Equal("0", doc.Rows[0][0]);
        Assert.Equal("299999", doc.Rows[^1][0]);
    }

    // ----- Filtering -----

    [Theory]
    [InlineData(FilterCondition.Contains, "an", false, "Ann|Dan")]
    [InlineData(FilterCondition.Contains, "AN", true, "")]
    [InlineData(FilterCondition.DoesNotContain, "an", false, "Bob|")]
    [InlineData(FilterCondition.EqualTo, "bob", false, "Bob")]
    [InlineData(FilterCondition.NotEqualTo, "bob", false, "Ann|Dan|")]
    [InlineData(FilterCondition.StartsWith, "d", false, "Dan")]
    [InlineData(FilterCondition.EndsWith, "n", false, "Ann|Dan")]
    [InlineData(FilterCondition.IsEmpty, "", false, "")]
    [InlineData(FilterCondition.IsNotEmpty, "", false, "Ann|Bob|Dan")]
    public void Filter_conditions(FilterCondition condition, string value, bool matchCase, string expected)
    {
        var doc = Doc("name\nAnn\nBob\nDan\n\"\"\n");
        var visible = RowFilter.Apply(doc.Rows, [new ColumnFilter(0, condition, value, matchCase)])!;
        var shown = string.Join("|", doc.Rows.Where(visible.Contains).Select(r => r[0]));
        if (condition == FilterCondition.IsEmpty) Assert.Single(visible);
        else Assert.Equal(expected, shown);
    }

    [Fact]
    public void Several_filters_must_all_match()
    {
        var doc = Doc("name,city\nAnn,Reno\nBob,Reno\nAnn,Boise\n");
        var visible = RowFilter.Apply(doc.Rows,
            [new ColumnFilter(0, FilterCondition.EqualTo, "Ann"), new ColumnFilter(1, FilterCondition.EqualTo, "Reno")])!;
        Assert.Equal([doc.Rows[0]], doc.Rows.Where(visible.Contains));
    }

    [Fact]
    public void No_filters_means_everything_is_visible()
    {
        Assert.Null(RowFilter.Apply(Doc("a\n1\n").Rows, []));
    }

    // ----- Search -----

    [Theory]
    [InlineData("port", false, false, false, "Portland, OR", true)]
    [InlineData("port", true, false, false, "Portland, OR", false)]
    [InlineData("reno", false, true, false, "Reno", true)]
    [InlineData("reno", false, true, false, "Reno NV", false)]
    [InlineData(@"\d{3}-\d{4}", false, false, true, "call 555-1234", true)]
    [InlineData(@"\d+", false, true, true, "12a", false)]
    [InlineData("", false, true, false, "", true)]   // whole cell + empty finds empty cells
    public void Matches(string text, bool matchCase, bool wholeCell, bool regex, string cell, bool expected)
    {
        Assert.Equal(expected, new CellMatcher(new SearchOptions(text, matchCase, wholeCell, regex)).IsMatch(cell));
    }

    [Fact]
    public void Replace_every_occurrence_in_a_cell()
    {
        var m = new CellMatcher(new SearchOptions("a"));
        Assert.Equal("bnnb", m.Replace("Anna", "b"));
    }

    [Fact]
    public void Replace_with_regex_groups()
    {
        var m = new CellMatcher(new SearchOptions(@"(\d{4})-(\d{2})-(\d{2})", UseRegex: true));
        Assert.Equal("01/31/2024", m.Replace("2024-01-31", "$2/$3/$1"));
    }

    [Fact]
    public void Replace_whole_cell()
    {
        var m = new CellMatcher(new SearchOptions("n/a", WholeCell: true));
        Assert.Equal("", m.Replace("N/A", ""));
        Assert.Equal("n/a here", m.Replace("n/a here", ""));
    }

    [Fact]
    public void Bad_regex_and_empty_text_are_reported()
    {
        Assert.Throws<ArgumentException>(() => new CellMatcher(new SearchOptions("(", UseRegex: true)));
        Assert.Throws<ArgumentException>(() => new CellMatcher(new SearchOptions("")));
    }

    // ----- Stats -----

    [Fact]
    public void Selection_stats()
    {
        var s = SelectionStats.Compute(["10", "20", "", "abc", "30", "10"]);
        Assert.Equal(6, s.Cells);
        Assert.Equal(5, s.NonEmpty);
        Assert.Equal(4, s.Distinct);
        Assert.Equal(4, s.Numbers);
        Assert.Equal(70, s.Sum);
        Assert.Equal(17.5, s.Average);
        Assert.Equal(10, s.Min);
        Assert.Equal(30, s.Max);
        Assert.Equal("Count: 5    Distinct: 4    Sum: 70    Average: 17.5    Min: 10    Max: 30", s.Format());
    }

    [Fact]
    public void Stats_without_numbers_show_counts_only()
    {
        Assert.Equal("Count: 2    Distinct: 1", SelectionStats.Compute(["x", "x"]).Format());
    }

    // ----- Go To -----

    private static readonly string[] Titles = ["ID", "Name", "City", "Full Name"];

    [Theory]
    [InlineData("120", 120, null)]
    [InlineData("1,200", 1200, null)]
    [InlineData("C", null, 2)]
    [InlineData("c", null, 2)]
    [InlineData("City", null, 2)]
    [InlineData("full name", null, 3)]
    [InlineData("ID", null, 0)]            // "ID" isn't a valid column letter here (only 4 columns), so it's a title
    [InlineData("C120", 120, 2)]
    [InlineData("120, C", 120, 2)]
    [InlineData("120 City", 120, 2)]
    [InlineData("Full Name 7", 7, 3)]
    [InlineData("City, 5", 5, 2)]
    public void Parses_go_to_addresses(string input, int? row, int? column)
    {
        Assert.True(CellAddress.TryParse(input, 4, Titles, out var r, out var c));
        Assert.Equal(row, r);
        Assert.Equal(column, c);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("Z")]          // only 4 columns
    [InlineData("Nowhere")]
    [InlineData("1, 2, 3")]
    public void Rejects_bad_go_to_addresses(string input)
    {
        Assert.False(CellAddress.TryParse(input, 4, Titles, out _, out _));
    }
}
