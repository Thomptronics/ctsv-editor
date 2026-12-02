using System.Text.Json;
using CtsvEditor.Core;
using CtsvEditor.Core.Exporting;

namespace CtsvEditor.Core.Tests;

public class ExportTests
{
    private static readonly DateTime When = new(2026, 12, 2, 14, 30, 0);

    private static CsvDocument Doc(string text, string name = "t.csv") =>
        CsvDocument.FromParse(name, FileFormat.Csv, new TextEncoding(EncodingChoices.Utf8, false, 0),
            DelimitedParser.Parse(text, FileFormat.Csv));

    private static IEnumerable<ExportRow> All(CsvDocument doc) => doc.Rows.Select((r, i) => new ExportRow(i + 1, r));

    /// <summary>The JSON the viewer reads, taken back out of the page.</summary>
    private static JsonElement Data(string html)
    {
        const string open = "<script type=\"application/json\" id=\"data\">";
        int start = html.IndexOf(open, StringComparison.Ordinal) + open.Length;
        int end = html.IndexOf("</script>", start, StringComparison.Ordinal);
        return JsonDocument.Parse(html[start..end]).RootElement;
    }

    [Fact]
    public void Page_contains_titles_rows_and_row_numbers()
    {
        var doc = Doc("Name,City\nAnn,Oslo\nBo,Rome\n");
        var data = Data(HtmlExporter.Build(doc, All(doc), When));

        Assert.Equal("t.csv", data.GetProperty("file").GetString());
        Assert.Equal("2026-12-02 14:30", data.GetProperty("exported").GetString());
        Assert.Equal(["Name", "City"], data.GetProperty("columns").EnumerateArray().Select(e => e.GetString()));
        var rows = data.GetProperty("rows").EnumerateArray().ToList();
        Assert.Equal(2, rows.Count);
        Assert.Equal(2, rows[1][0].GetInt32());
        Assert.Equal("Rome", rows[1][2].GetString());
    }

    [Fact]
    public void Exporting_some_rows_keeps_their_file_row_numbers()
    {
        var doc = Doc("A\nx\ny\nz\n");
        var data = Data(HtmlExporter.Build(doc, [new ExportRow(3, doc.Rows[2])], When));

        Assert.Equal(3, data.GetProperty("totalRows").GetInt32());
        var only = data.GetProperty("rows")[0];
        Assert.Equal(3, only[0].GetInt32());
        Assert.Equal("z", only[1].GetString());
    }

    [Fact]
    public void Markup_in_cells_cannot_end_the_script_or_become_html()
    {
        var doc = Doc("Col\n\"</script><script>alert(1)</script>\"\n<b>bold</b> & 'q'\n", "a<b>.csv");
        string html = HtmlExporter.Build(doc, All(doc), When);

        // Only the page's own two script elements end; no cell text appears as raw markup.
        Assert.Equal(2, CountOf(html, "</script>"));
        Assert.DoesNotContain("<b>bold", html);
        Assert.DoesNotContain("alert(1)</script>", html);
        Assert.Contains("<title>a&lt;b&gt;.csv</title>", html);

        // …but the viewer still gets the exact text back.
        var rows = Data(html).GetProperty("rows");
        Assert.Equal("</script><script>alert(1)</script>", rows[0][1].GetString());
        Assert.Equal("<b>bold</b> & 'q'", rows[1][1].GetString());
    }

    [Fact]
    public void Line_breaks_tabs_and_non_ascii_text_survive()
    {
        var doc = Doc("Note\n\"two\nlines\ttab\"\nCafé – 東京\n");
        var rows = Data(HtmlExporter.Build(doc, All(doc), When)).GetProperty("rows");

        Assert.Equal("two\nlines\ttab", rows[0][1].GetString());
        Assert.Equal("Café – 東京", rows[1][1].GetString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Frozen_first_column_is_passed_to_the_viewer(bool freeze)
    {
        var doc = Doc("A,B\n1,2\n");
        var data = Data(HtmlExporter.Build(doc, All(doc), When, freezeFirstColumn: freeze));
        Assert.Equal(freeze, data.GetProperty("freezeFirstColumn").GetBoolean());
    }

    [Fact]
    public void Empty_titles_use_column_letters()
    {
        var doc = Doc(",B\n1,2\n");
        var cols = Data(HtmlExporter.Build(doc, All(doc), When)).GetProperty("columns");
        Assert.Equal("A", cols[0].GetString());
    }

    [Fact]
    public void Page_loads_nothing_from_elsewhere()
    {
        var doc = Doc("A\n1\n");
        string html = HtmlExporter.Build(doc, All(doc), When);
        Assert.Contains("default-src 'none'", html);
        Assert.DoesNotContain("src=\"http", html);
        Assert.DoesNotContain("href=\"http", html);
    }

    [Fact]
    public void Save_writes_utf8_without_bom()
    {
        var doc = Doc("A\né\n");
        string path = Path.Combine(Path.GetTempPath(), $"ctsv-export-{Guid.NewGuid():N}.html");
        try
        {
            HtmlExporter.Save(path, doc, All(doc), When);
            var bytes = File.ReadAllBytes(path);
            Assert.False(bytes is [0xEF, 0xBB, 0xBF, ..]);
            Assert.Contains("\"é\"", File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static int CountOf(string s, string part)
    {
        int n = 0;
        for (int i = s.IndexOf(part, StringComparison.Ordinal); i >= 0; i = s.IndexOf(part, i + 1, StringComparison.Ordinal)) n++;
        return n;
    }
}
