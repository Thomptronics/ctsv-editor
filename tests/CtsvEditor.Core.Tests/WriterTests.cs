using System.Text;
using CtsvEditor.Core;
using CtsvEditor.Core.Writing;

namespace CtsvEditor.Core.Tests;

public class WriterTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("ctsv-writer-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Path(string name) => System.IO.Path.Combine(_dir, name);

    private static CsvDocument Parse(string text, FileFormat format) =>
        CsvDocument.FromParse("x." + format.ToString().ToLowerInvariant(), format,
            new TextEncoding(EncodingChoices.Utf8, false, 0), DelimitedParser.Parse(text, format));

    // ----- Faithful save -----

    [Theory]
    [InlineData("a,b,c\r\n1,2,3\r\n")]
    [InlineData("a,b,c\n1,2,3")]
    [InlineData("\"a\",\"b\"\r\n\"1\",\"2\"\r\n")]                         // every field quoted
    [InlineData("name,note\r\n\"Lee, Ann\",plain\r\n\"x\",\"say \"\"hi\"\"\"\r\n")] // mixed quoting
    [InlineData("h1,h2\r\n\"two\r\nlines\",x\r\n")]                       // line break in a cell
    [InlineData("a,b\n1,2\n\n\n")]                                         // trailing blank lines
    [InlineData("a,,c\r\n,,\r\n")]                                         // empty fields
    [InlineData("only")]
    [InlineData("")]
    public void Csv_round_trip_is_identical(string text)
    {
        Assert.Equal(text, DocumentWriter.WriteToString(Parse(text, FileFormat.Csv), FileFormat.Csv));
    }

    [Theory]
    [InlineData("a\tb\r\n1\t2\r\n")]
    [InlineData("\"q\"\tx,y\n1\t\n")]
    public void Tsv_round_trip_is_identical(string text)
    {
        Assert.Equal(text, DocumentWriter.WriteToString(Parse(text, FileFormat.Tsv), FileFormat.Tsv));
    }

    [Theory]
    [InlineData(new byte[0], "utf8")]
    [InlineData(new byte[] { 0xEF, 0xBB, 0xBF }, "utf8bom")]
    public void Saved_file_bytes_match_original(byte[] bom, string name)
    {
        var body = Encoding.UTF8.GetBytes("Név,\"Ár, Ft\"\r\nAnn,\"1,5\"\r\n");
        var original = bom.Concat(body).ToArray();
        var path = Path(name + ".csv");
        File.WriteAllBytes(path, original);

        var doc = DocumentLoader.Load(path);
        DocumentWriter.Save(doc, path, FileFormat.Csv);

        Assert.Equal(original, File.ReadAllBytes(path));
    }

    [Fact]
    public void Windows_1252_round_trip()
    {
        byte[] original = [.. "Caf"u8, 0xE9, .. ",x\r\n"u8];
        var path = Path("w.csv");
        File.WriteAllBytes(path, original);
        var doc = DocumentLoader.Load(path);
        DocumentWriter.Save(doc, path, FileFormat.Csv);
        Assert.Equal(original, File.ReadAllBytes(path));
    }

    [Fact]
    public void Characters_the_encoding_cannot_store_throw_instead_of_being_lost()
    {
        var path = Path("w.csv");
        File.WriteAllBytes(path, [.. "Caf"u8, 0xE9, .. "\r\n"u8]);
        var doc = DocumentLoader.Load(path);
        doc.History.Execute(Editing.EditCellsCommand.Create(doc, "Edit", [(doc.TitleRow, 0, "日本")])!);

        Assert.Throws<EncoderFallbackException>(() => DocumentWriter.Save(doc, path, FileFormat.Csv));
        Assert.Equal([.. "Caf"u8, 0xE9, .. "\r\n"u8], File.ReadAllBytes(path));   // original untouched
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));                         // no temp file left behind
    }

    [Fact]
    public void Edited_cell_that_needs_quotes_gets_them()
    {
        var doc = Parse("a,b\r\n1,2\r\n", FileFormat.Csv);
        doc.History.Execute(Editing.EditCellsCommand.Create(doc, "Edit", [(doc.Rows[0], 1, "x, \"y\"")])!);
        Assert.Equal("a,b\r\n1,\"x, \"\"y\"\"\"\r\n", DocumentWriter.WriteToString(doc, FileFormat.Csv));
    }

    [Fact]
    public void Padded_rows_are_written_padded()
    {
        var doc = Parse("a,b,c\n1\n", FileFormat.Csv);
        Assert.Equal("a,b,c\n1,,\n", DocumentWriter.WriteToString(doc, FileFormat.Csv));
    }

    [Fact]
    public void Padded_cells_in_an_all_quoted_row_are_quoted()
    {
        var doc = Parse("\"a\",\"b\",\"c\"\n\"1\"\n", FileFormat.Csv);
        Assert.Equal("\"a\",\"b\",\"c\"\n\"1\",\"\",\"\"\n", DocumentWriter.WriteToString(doc, FileFormat.Csv));
    }

    // ----- Conversion (R9, R10) -----

    [Fact]
    public void Csv_to_tsv_removes_quotes_and_undoubles_inner_quotes()
    {
        var doc = Parse("\"Name\",\"City\"\r\n\"Ann\",\"Portland, OR\"\r\nBob,\"say \"\"hi\"\"\"\r\n", FileFormat.Csv);
        Assert.Equal("Name\tCity\r\nAnn\tPortland, OR\r\nBob\tsay \"hi\"\r\n", DocumentWriter.WriteToString(doc, FileFormat.Tsv));
    }

    [Fact]
    public void Tsv_to_csv_quotes_every_cell_and_doubles_inner_quotes()
    {
        var doc = Parse("Name\tNote\r\nAnn\t1,5\r\nBob\tsay \"hi\"\r\n\t\r\n", FileFormat.Tsv);
        Assert.Equal("\"Name\",\"Note\"\r\n\"Ann\",\"1,5\"\r\n\"Bob\",\"say \"\"hi\"\"\"\r\n\"\",\"\"\r\n",
            DocumentWriter.WriteToString(doc, FileFormat.Csv));
    }

    [Fact]
    public void Tsv_to_csv_leaves_already_quoted_cells_alone()
    {
        var doc = Parse("\"Name\"\t\"a \"\"b\"\"\"\r\n", FileFormat.Tsv);
        Assert.Equal("\"Name\",\"a \"\"b\"\"\"\r\n", DocumentWriter.WriteToString(doc, FileFormat.Csv));
    }

    [Theory]
    [InlineData("\"abc\"", true)]
    [InlineData("\"\"", true)]
    [InlineData("\"a \"\"b\"\" c\"", true)]
    [InlineData("\"a\"b\"", false)]
    [InlineData("\"abc", false)]
    [InlineData("abc", false)]
    [InlineData("\"", false)]
    public void Recognizes_already_quoted_fields(string value, bool expected)
    {
        Assert.Equal(expected, DocumentWriter.IsQuotedCsvField(value));
    }

    [Fact]
    public void Csv_to_tsv_to_csv_keeps_every_value()
    {
        var csv = "Name,Note\r\n\"Lee, Ann\",\"say \"\"hi\"\"\"\r\nBob,plain\r\n";
        var tsvDoc = Parse(DocumentWriter.WriteToString(Parse(csv, FileFormat.Csv), FileFormat.Tsv), FileFormat.Tsv);
        var back = Parse(DocumentWriter.WriteToString(tsvDoc, FileFormat.Csv), FileFormat.Csv);
        var original = Parse(csv, FileFormat.Csv);

        Assert.Equal(original.TitleRow.Cells, back.TitleRow.Cells);
        Assert.Equal(original.Rows.Select(r => r.Cells.ToArray()), back.Rows.Select(r => r.Cells.ToArray()));
    }

    [Fact]
    public void Save_as_other_format_writes_new_file_and_leaves_original()
    {
        var csvPath = Path("p.csv");
        File.WriteAllText(csvPath, "a,b\r\n\"1,5\",2\r\n");
        var doc = DocumentLoader.Load(csvPath);
        var tsvPath = Path("p.tsv");
        DocumentWriter.Save(doc, tsvPath, FileFormat.Tsv);

        Assert.Equal("a\tb\r\n1,5\t2\r\n", File.ReadAllText(tsvPath));
        Assert.Equal("a,b\r\n\"1,5\",2\r\n", File.ReadAllText(csvPath));
    }

    // ----- R11 -----

    [Fact]
    public void Finds_cells_with_tabs_or_line_breaks()
    {
        var doc = Parse("\"Ti\ttle\",b\r\nok,\"two\r\nlines\"\r\nfine,also\r\n", FileFormat.Csv);
        var cells = TsvSafety.FindProblemCells(doc);
        Assert.Equal([new CellRef(0, 0), new CellRef(1, 1)], cells);
        Assert.Equal("Row 1, column B", cells[1].Describe());
    }

    [Fact]
    public void Replace_command_swaps_tabs_and_line_breaks_for_spaces_and_can_be_undone()
    {
        var doc = Parse("a,\"x\ty\"\r\n\"1\r\n2\",\"3\n4\r5\"\r\n", FileFormat.Csv);
        var cmd = TsvSafety.CreateReplaceCommand(doc)!;
        doc.History.Execute(cmd);

        Assert.Equal("x y", doc.TitleRow[1]);
        Assert.Equal("1 2", doc.Rows[0][0]);
        Assert.Equal("3 4 5", doc.Rows[0][1]);
        Assert.Empty(TsvSafety.FindProblemCells(doc));

        doc.History.Undo();
        Assert.Equal("1\r\n2", doc.Rows[0][0]);
    }
}
