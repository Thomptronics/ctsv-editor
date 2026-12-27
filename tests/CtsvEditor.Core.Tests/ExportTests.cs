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
    public void Web_addresses_reach_the_viewer_unchanged_and_only_https_is_linked()
    {
        var doc = Doc("Site\n\"https://example.com/a?b=1&c='2'\"\n");
        string html = HtmlExporter.Build(doc, All(doc), When);

        Assert.Equal("https://example.com/a?b=1&c='2'", Data(html).GetProperty("rows")[0][1].GetString());
        // The links themselves are made by the page's script.
        Assert.Contains(@"var LINK = /^(\s*)(https:\/\/", html);
        Assert.Contains("a.rel = \"noopener noreferrer\"", html);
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

    // ----- Converting a file (command line) -----

    private static string TempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ctsv-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Theory]
    [InlineData("people.csv", "Name,City\r\nAnn,Oslo\r\nBo,Rome\r\n")]
    [InlineData("people.TSV", "Name\tCity\r\nAnn\tOslo\r\nBo\tRome\r\n")]
    public void Convert_file_writes_html_next_to_the_input_by_default(string name, string text)
    {
        string dir = TempDir();
        try
        {
            string input = Path.Combine(dir, name);
            File.WriteAllText(input, text);
            var (doc, output) = HtmlExporter.ConvertFile(input, null, When);

            Assert.Equal(Path.Combine(dir, "people.html"), output);
            Assert.Equal(2, doc.Rows.Count);
            var data = Data(File.ReadAllText(output));
            Assert.Equal(["Name", "City"], data.GetProperty("columns").EnumerateArray().Select(e => e.GetString()));
            Assert.Equal("Rome", data.GetProperty("rows")[1][2].GetString());
            Assert.False(File.Exists(output + ".tmp"));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Convert_file_writes_to_a_given_output_and_replaces_it()
    {
        string dir = TempDir();
        try
        {
            string input = Path.Combine(dir, "a.csv"), output = Path.Combine(dir, "out", "page.html");
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            File.WriteAllText(input, "X\n1\n");
            File.WriteAllText(output, "old");
            var (_, written) = HtmlExporter.ConvertFile(input, output, When, freezeFirstColumn: true);

            Assert.Equal(output, written);
            Assert.True(Data(File.ReadAllText(output)).GetProperty("freezeFirstColumn").GetBoolean());
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Convert_file_refuses_other_file_types_missing_files_and_overwriting_the_input()
    {
        string dir = TempDir();
        try
        {
            string txt = Path.Combine(dir, "notes.txt"), csv = Path.Combine(dir, "a.csv");
            File.WriteAllText(txt, "x");
            File.WriteAllText(csv, "X\n1\n");
            Assert.Throws<UnsupportedFileTypeException>(() => HtmlExporter.ConvertFile(txt, null, When));
            Assert.Throws<FileNotFoundException>(() => HtmlExporter.ConvertFile(Path.Combine(dir, "missing.csv"), null, When));
            Assert.Throws<ArgumentException>(() => HtmlExporter.ConvertFile(csv, Path.Combine(dir, "A.CSV"), When));
            Assert.Equal("X\n1\n", File.ReadAllText(csv));
            Assert.False(File.Exists(Path.Combine(dir, "notes.html")));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    // ----- Security Answers become tooltips on Password -----

    private static List<(int Row, int Cell, string Text)> Tips(JsonElement data) =>
        data.GetProperty("tips").EnumerateArray()
            .Select(t => (t[0].GetInt32(), t[1].GetInt32(), t[2].GetString()!)).ToList();

    [Fact]
    public void Security_answers_before_password_are_hidden_and_become_its_tooltips()
    {
        var doc = Doc("Site,Security Answers,Password,Notes\n" +
                      "a.com,Pet: Rex,pw1,x\n" +      // both: tooltip
                      "b.com,,pw2,y\n" +              // no answers: no tooltip
                      "c.com,Pet: Tom,,z\n" +         // no password: no tooltip
                      "d.com,\"Q1: A\nQ2: B\",pw4,w\n");
        var data = Data(HtmlExporter.Build(doc, All(doc), When));

        Assert.Equal(["Site", "Password", "Notes"], data.GetProperty("columns").EnumerateArray().Select(e => e.GetString()));
        var rows = data.GetProperty("rows").EnumerateArray().ToList();
        Assert.Equal(4, rows[0].GetArrayLength());   // row number + 3 shown cells
        Assert.Equal("pw1", rows[0][2].GetString());
        Assert.Equal([(0, 2, "Pet: Rex"), (3, 2, "Q1: A\nQ2: B")], Tips(data));
        Assert.DoesNotContain(rows.SelectMany(r => r.EnumerateArray()), e => e.ValueKind == JsonValueKind.String && e.GetString() == "Pet: Tom");
    }

    [Theory]
    [InlineData("Password,Security Answers,Notes\np,a,n\n")]       // wrong order
    [InlineData("Security Answers,Notes,Password\na,n,p\n")]       // not next to each other
    [InlineData("Security Answers,Notes\na,n\n")]                  // no Password column
    public void Without_the_pair_every_column_is_shown_and_there_are_no_tooltips(string csv)
    {
        var doc = Doc(csv);
        var data = Data(HtmlExporter.Build(doc, All(doc), When));
        Assert.Equal(doc.ColumnCount, data.GetProperty("columns").GetArrayLength());
        Assert.Empty(Tips(data));
    }

    [Fact]
    public void Pair_titles_ignore_case_and_spaces_and_follow_exported_rows()
    {
        var doc = Doc(" security answers ,PASSWORD\nA1,P1\nA2,P2\nA3,P3\n");
        var data = Data(HtmlExporter.Build(doc, [new ExportRow(3, doc.Rows[2])], When));   // e.g. filtered
        Assert.Equal(["PASSWORD"], data.GetProperty("columns").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal([(0, 1, "A3")], Tips(data));
    }

    [Fact]
    public void Frozen_first_column_is_the_first_shown_column()
    {
        var doc = Doc("Security Answers,Password,Site\na,p,s\n");
        var data = Data(HtmlExporter.Build(doc, All(doc), When, freezeFirstColumn: true));
        Assert.True(data.GetProperty("freezeFirstColumn").GetBoolean());
        Assert.Equal("Password", data.GetProperty("columns")[0].GetString());
    }

    private static int CountOf(string s, string part)
    {
        int n = 0;
        for (int i = s.IndexOf(part, StringComparison.Ordinal); i >= 0; i = s.IndexOf(part, i + 1, StringComparison.Ordinal)) n++;
        return n;
    }
}
