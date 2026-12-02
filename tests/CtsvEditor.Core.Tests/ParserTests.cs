using CtsvEditor.Core;

namespace CtsvEditor.Core.Tests;

public class ParserTests
{
    private static string[][] Cells(string text, FileFormat format) =>
        DelimitedParser.Parse(text, format).Rows.Select(r => r.Cells).ToArray();

    [Fact]
    public void Simple_csv()
    {
        var rows = Cells("a,b,c\r\n1,2,3\r\n", FileFormat.Csv);
        Assert.Equal([["a", "b", "c"], ["1", "2", "3"]], rows);
    }

    [Fact]
    public void Quoted_fields_with_delimiter_quotes_and_line_breaks()
    {
        var rows = Cells("\"a,b\",\"say \"\"hi\"\"\",\"two\r\nlines\"\nx,y,z", FileFormat.Csv);
        Assert.Equal([["a,b", "say \"hi\"", "two\r\nlines"], ["x", "y", "z"]], rows);
    }

    [Fact]
    public void Empty_fields_and_empty_quoted_field()
    {
        var rows = Cells(",\"\",\n", FileFormat.Csv);
        Assert.Equal([["", "", ""]], rows);
    }

    [Fact]
    public void Quote_inside_unquoted_field_is_literal()
    {
        var rows = Cells("ab\"c,d", FileFormat.Csv);
        Assert.Equal([["ab\"c", "d"]], rows);
    }

    [Fact]
    public void Text_after_closing_quote_is_kept()
    {
        var rows = Cells("\"ab\"cd,e", FileFormat.Csv);
        Assert.Equal([["abcd", "e"]], rows);
    }

    [Fact]
    public void Tsv_takes_quotes_literally()
    {
        var rows = Cells("\"a\"\tb,c\n1\t2", FileFormat.Tsv);
        Assert.Equal([["\"a\"", "b,c"], ["1", "2"]], rows);
    }

    [Fact]
    public void No_trailing_line_break()
    {
        var result = DelimitedParser.Parse("a,b\n1,2", FileFormat.Csv);
        Assert.Equal(2, result.Rows.Count);
        Assert.False(result.EndsWithLineBreak);
    }

    [Fact]
    public void Trailing_blank_lines_are_dropped_and_counted()
    {
        var result = DelimitedParser.Parse("a,b\n1,2\n\n\n", FileFormat.Csv);
        Assert.Equal(2, result.Rows.Count);
        Assert.True(result.EndsWithLineBreak);
        Assert.Equal(2, result.TrailingBlankLines);
    }

    [Fact]
    public void Trailing_delimiter_at_end_of_file_makes_empty_last_field()
    {
        var rows = Cells("a,", FileFormat.Csv);
        Assert.Equal([["a", ""]], rows);
    }

    [Theory]
    [InlineData("a\r\nb\r\n", LineEnding.CrLf)]
    [InlineData("a\nb\n", LineEnding.Lf)]
    [InlineData("a\rb\r", LineEnding.Cr)]
    [InlineData("a\r\nb\n", LineEnding.Mixed)]
    [InlineData("a", LineEnding.None)]
    public void Detects_line_endings(string text, LineEnding expected)
    {
        Assert.Equal(expected, DelimitedParser.Parse(text, FileFormat.Csv).LineEnding);
    }

    [Fact]
    public void Line_breaks_inside_quotes_do_not_count_as_line_endings()
    {
        var result = DelimitedParser.Parse("\"x\r\ny\"\na\n", FileFormat.Csv);
        Assert.Equal(LineEnding.Lf, result.LineEnding);
    }

    [Fact]
    public void Start_lines_account_for_line_breaks_inside_quotes()
    {
        var result = DelimitedParser.Parse("h\n\"a\nb\nc\"\nnext\n", FileFormat.Csv);
        Assert.Equal([1, 2, 5], result.Rows.Select(r => r.StartLine));
    }

    [Fact]
    public void Unclosed_quote_is_reported_and_content_kept()
    {
        var result = DelimitedParser.Parse("a,b\n\"oops,c\nd", FileFormat.Csv);
        Assert.Equal(2, result.UnclosedQuoteLine);
        Assert.Equal("oops,c\nd", result.Rows[1].Cells[0]);
    }

    [Fact]
    public void Empty_text_has_no_rows()
    {
        Assert.Empty(DelimitedParser.Parse("", FileFormat.Csv).Rows);
    }

    [Fact]
    public void Quoted_empty_last_row_is_data_not_a_blank_line()
    {
        var result = DelimitedParser.Parse("a\n1\n\"\"\n", FileFormat.Csv);
        Assert.Equal(3, result.Rows.Count);
        Assert.Equal(0, result.TrailingBlankLines);
    }
}
