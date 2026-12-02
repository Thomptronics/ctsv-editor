using CtsvEditor.Core;
using CtsvEditor.Core.Editing;

namespace CtsvEditor.Core.Tests;

public class EditingTests
{
    private static CsvDocument Doc(int dataRows)
    {
        var text = "id,v\n" + string.Concat(Enumerable.Range(1, dataRows).Select(i => $"{i},v{i}\n"));
        return CsvDocument.FromParse("t.csv", FileFormat.Csv, new TextEncoding(EncodingChoices.Utf8, false, 0),
            DelimitedParser.Parse(text, FileFormat.Csv));
    }

    private static string Order(CsvDocument doc) => string.Join(",", doc.Rows.Select(r => r[0]));

    [Fact]
    public void Edit_cell_undo_redo_and_dirty_tracking()
    {
        var doc = Doc(2);
        Assert.False(doc.IsDirty);

        doc.History.Execute(EditCellsCommand.Create(doc, "Edit Cell", [(doc.Rows[0], 1, "new")])!);
        Assert.Equal("new", doc.Rows[0][1]);
        Assert.True(doc.IsDirty);
        Assert.Equal("Edit Cell", doc.History.UndoName);

        doc.History.Undo();
        Assert.Equal("v1", doc.Rows[0][1]);
        Assert.False(doc.IsDirty);   // back at the save point

        doc.History.Redo();
        Assert.Equal("new", doc.Rows[0][1]);
        Assert.True(doc.IsDirty);
    }

    [Fact]
    public void Saving_moves_the_save_point()
    {
        var doc = Doc(1);
        doc.History.Execute(EditCellsCommand.Create(doc, "Edit", [(doc.Rows[0], 1, "a")])!);
        doc.MarkSaved();
        Assert.False(doc.IsDirty);
        doc.History.Undo();
        Assert.True(doc.IsDirty);    // undoing past the save differs from the file
    }

    [Fact]
    public void New_edit_after_undo_clears_redo()
    {
        var doc = Doc(1);
        doc.History.Execute(EditCellsCommand.Create(doc, "A", [(doc.Rows[0], 1, "a")])!);
        doc.History.Undo();
        doc.History.Execute(EditCellsCommand.Create(doc, "B", [(doc.Rows[0], 1, "b")])!);
        Assert.False(doc.History.CanRedo);
    }

    [Fact]
    public void Unchanged_cells_make_no_command()
    {
        var doc = Doc(1);
        Assert.Null(EditCellsCommand.Create(doc, "Edit", [(doc.Rows[0], 1, "v1")]));
    }

    [Fact]
    public void Title_edits_are_flagged()
    {
        var doc = Doc(1);
        var cmd = EditCellsCommand.Create(doc, "Rename", [(doc.TitleRow, 0, "ID")])!;
        Assert.True(cmd.Kind.HasFlag(EditKind.Titles));
        doc.History.Execute(cmd);
        Assert.Equal("ID", doc.TitleRow[0]);
    }

    [Fact]
    public void Padded_document_is_dirty_until_saved()
    {
        var doc = CsvDocument.FromParse("t.csv", FileFormat.Csv, new TextEncoding(EncodingChoices.Utf8, false, 0),
            DelimitedParser.Parse("a,b\n1\n", FileFormat.Csv));
        Assert.True(doc.IsDirty);
        doc.MarkSaved();
        Assert.False(doc.IsDirty);
    }

    [Theory]
    [InlineData(new[] { 0 }, "2,3,4,5")]
    [InlineData(new[] { 4 }, "1,2,3,4")]
    [InlineData(new[] { 1, 3 }, "1,3,5")]
    [InlineData(new[] { 3, 1, 1 }, "1,3,5")]           // unsorted and duplicate indexes
    [InlineData(new[] { 0, 1, 2, 3, 4 }, "")]
    public void Delete_rows_and_undo(int[] indexes, string expected)
    {
        var doc = Doc(5);
        doc.History.Execute(new DeleteRowsCommand(doc, indexes));
        Assert.Equal(expected, Order(doc));
        doc.History.Undo();
        Assert.Equal("1,2,3,4,5", Order(doc));
    }

    [Theory]
    [InlineData(new[] { 0 }, 3, "2,3,1,4,5")]        // drag row 1 down, drop before row 4
    [InlineData(new[] { 4 }, 0, "5,1,2,3,4")]        // drag last row to the top
    [InlineData(new[] { 0 }, 5, "2,3,4,5,1")]        // to the end
    [InlineData(new[] { 1, 3 }, 0, "2,4,1,3,5")]     // two separate rows to the top, keeping their order
    [InlineData(new[] { 0, 1 }, 4, "3,4,1,2,5")]
    [InlineData(new[] { 1, 2 }, 2, "1,2,3,4,5")]     // dropped where they already are
    public void Move_rows_and_undo(int[] indexes, int insertBefore, string expected)
    {
        var doc = Doc(5);
        var cmd = new MoveRowsCommand(doc, indexes, insertBefore);
        doc.History.Execute(cmd);
        Assert.Equal(expected, Order(doc));
        doc.History.Undo();
        Assert.Equal("1,2,3,4,5", Order(doc));
        doc.History.Redo();
        Assert.Equal(expected, Order(doc));
    }

    [Theory]
    [InlineData(new[] { 1, 2 }, 1, true)]
    [InlineData(new[] { 1, 2 }, 3, true)]
    [InlineData(new[] { 1, 2 }, 4, false)]
    [InlineData(new[] { 1, 3 }, 2, false)]
    public void Move_no_op_detection(int[] indexes, int insertBefore, bool noOp)
    {
        Assert.Equal(noOp, new MoveRowsCommand(Doc(5), indexes, insertBefore).IsNoOp);
    }

    [Fact]
    public void Row_ops_on_a_large_document()
    {
        var doc = Doc(200_000);
        var every3rd = Enumerable.Range(0, 200_000).Where(i => i % 3 == 0).ToArray();
        doc.History.Execute(new DeleteRowsCommand(doc, every3rd));
        Assert.Equal(200_000 - every3rd.Length, doc.Rows.Count);
        doc.History.Execute(new MoveRowsCommand(doc, [0, 10, 20], doc.Rows.Count));
        doc.History.Undo();
        doc.History.Undo();
        Assert.Equal(Enumerable.Range(1, 200_000).Select(i => i.ToString()), doc.Rows.Select(r => r[0]));
    }

    [Fact]
    public void Edits_follow_rows_after_moves()
    {
        var doc = Doc(3);
        var row1 = doc.Rows[0];
        doc.History.Execute(EditCellsCommand.Create(doc, "Edit", [(row1, 1, "changed")])!);
        doc.History.Execute(new MoveRowsCommand(doc, [0], 3));
        doc.History.Undo();   // move
        doc.History.Undo();   // edit
        Assert.Equal("v1", doc.Rows[0][1]);
    }
}
