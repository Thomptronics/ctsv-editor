using System.Text;
using CtsvEditor.Core;

namespace CtsvEditor.Core.Tests;

public class DocumentTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("ctsv-tests-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string WriteFile(string name, byte[] bytes)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private string WriteFile(string name, string text) => WriteFile(name, new UTF8Encoding(false).GetBytes(text));

    [Theory]
    [InlineData("data.csv", FileFormat.Csv)]
    [InlineData("DATA.CSV", FileFormat.Csv)]
    [InlineData("data.tsv", FileFormat.Tsv)]
    [InlineData("data.Tsv", FileFormat.Tsv)]
    public void Supported_extensions(string name, FileFormat expected)
    {
        Assert.Equal(expected, FileFormats.FromPath(name));
    }

    [Theory]
    [InlineData("data.txt")]
    [InlineData("data.xlsx")]
    [InlineData("data")]
    [InlineData("data.csv.bak")]
    public void Other_extensions_are_refused(string name)
    {
        Assert.Null(FileFormats.FromPath(name));
        var path = WriteFile(name, "a,b\n");
        Assert.Throws<UnsupportedFileTypeException>(() => DocumentLoader.Load(path));
    }

    [Fact]
    public void First_row_becomes_titles()
    {
        var doc = DocumentLoader.Load(WriteFile("t.csv", "Name,Age\nAnn,30\nBob,41\n"));
        Assert.Equal(["Name", "Age"], doc.TitleRow.Cells);
        Assert.Equal(2, doc.Rows.Count);
        Assert.Equal("Bob", doc.Rows[1][0]);
        Assert.Equal(2, doc.ColumnCount);
        Assert.Null(doc.RaggedRows);
        Assert.False(doc.IsDirty);
    }

    [Fact]
    public void Tsv_file_splits_on_tabs()
    {
        var doc = DocumentLoader.Load(WriteFile("t.tsv", "A\tB\n1,5\t2\n"));
        Assert.Equal(FileFormat.Tsv, doc.Format);
        Assert.Equal("1,5", doc.Rows[0][0]);
    }

    [Fact]
    public void Ragged_rows_are_reported_and_short_rows_padded()
    {
        var doc = DocumentLoader.Load(WriteFile("r.csv", "a,b,c\n1,2,3\n4,5\n6,7,8,9\n10,11,12\n"));
        var report = Assert.IsType<RaggedRowReport>(doc.RaggedRows);

        Assert.Equal(3, report.ExpectedColumns);
        Assert.Equal(4, report.PaddedToColumns);
        Assert.Equal([2, 3], report.Entries.Select(e => e.RowIndex));   // data rows 2 and 3
        Assert.Equal([3, 4], report.Entries.Select(e => e.Line));
        Assert.Equal([2, 4], report.Entries.Select(e => e.ColumnCount));

        Assert.Equal(4, doc.ColumnCount);
        Assert.All(doc.Rows, r => Assert.Equal(4, r.Count));
        Assert.Equal(4, doc.TitleRow.Count);
        Assert.Equal(["4", "5", "", ""], doc.Rows[1].Cells);
        Assert.Equal(["6", "7", "8", "9"], doc.Rows[2].Cells);   // long row keeps all its data
        Assert.True(doc.IsDirty);
        Assert.Equal("2 rows don't have the expected 3 columns. To keep all the data, every row now has 4 columns: " +
                     "empty cells were added to the end of 4 rows with fewer.", report.Summary);
    }

    [Fact]
    public void Short_title_row_is_reported_and_padded_with_blank_titles()
    {
        var doc = DocumentLoader.Load(WriteFile("h.csv", "a,b\n1,2,3\n4,5,6\n"));
        var entry = Assert.Single(doc.RaggedRows!.Entries);
        Assert.Equal(0, entry.RowIndex);
        Assert.Equal("Title row", entry.Label);
        Assert.Equal(["a", "b", ""], doc.TitleRow.Cells);
    }

    [Fact]
    public void Ragged_report_text_names_each_row()
    {
        var doc = DocumentLoader.Load(WriteFile("r.csv", "a,b\n1\n2,3\n"));
        var text = doc.RaggedRows!.FullText();
        Assert.Contains("Row 1 (line 2): 1 columns, fewer than the expected 2", text);
    }

    [Fact]
    public void Empty_file_loads_with_no_columns()
    {
        var doc = DocumentLoader.Load(WriteFile("e.csv", ""));
        Assert.Equal(0, doc.ColumnCount);
        Assert.Empty(doc.Rows);
        Assert.Equal(0, doc.TitleRow.Count);
    }

    [Fact]
    public void Utf8_with_bom_is_detected_and_bom_not_in_first_title()
    {
        var bytes = new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes("Név,Ár\n")).ToArray();
        var doc = DocumentLoader.Load(WriteFile("b.csv", bytes));
        Assert.True(doc.Encoding.HasBom);
        Assert.Equal("UTF-8 with BOM", doc.Encoding.DisplayName);
        Assert.Equal("Név", doc.TitleRow[0]);
    }

    [Fact]
    public void Utf16_le_with_bom_is_detected()
    {
        var enc = new UnicodeEncoding(false, true);
        var bytes = enc.GetPreamble().Concat(enc.GetBytes("x,y\n1,2\n")).ToArray();
        var doc = DocumentLoader.Load(WriteFile("u16.csv", bytes));
        Assert.Equal("UTF-16 LE with BOM", doc.Encoding.DisplayName);
        Assert.Equal("2", doc.Rows[0][1]);
    }

    [Fact]
    public void Invalid_utf8_falls_back_to_windows_1252()
    {
        byte[] bytes = [.. "Caf"u8, 0xE9, .. ",x\n"u8];   // "Café" in Windows-1252
        var doc = DocumentLoader.Load(WriteFile("w.csv", bytes));
        Assert.Equal("Windows-1252", doc.Encoding.DisplayName);
        Assert.Equal("Café", doc.TitleRow[0]);
    }

    [Fact]
    public void Encoding_can_be_overridden()
    {
        byte[] bytes = [.. "Caf"u8, 0xC3, 0xA9, .. "\n"u8];   // "Café" in UTF-8
        var doc = DocumentLoader.Load(WriteFile("o.csv", bytes), EncodingChoices.Windows1252);
        Assert.Equal("CafÃ©", doc.TitleRow[0]);
    }

    [Fact]
    public void File_held_open_by_another_program_can_still_be_read()
    {
        var path = WriteFile("locked.csv", "a,b\n1,2\n");
        using var other = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        Assert.Single(DocumentLoader.Load(path).Rows);
    }

    [Theory]
    [InlineData(0, "A")]
    [InlineData(25, "Z")]
    [InlineData(26, "AA")]
    [InlineData(51, "AZ")]
    [InlineData(52, "BA")]
    [InlineData(701, "ZZ")]
    [InlineData(702, "AAA")]
    public void Column_letters(int index, string expected)
    {
        Assert.Equal(expected, ColumnNames.Letter(index));
    }
}
