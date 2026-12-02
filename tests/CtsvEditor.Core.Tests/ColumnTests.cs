using CtsvEditor.Core;
using CtsvEditor.Core.Editing;
using CtsvEditor.Core.Writing;

namespace CtsvEditor.Core.Tests;

public class ColumnTests
{
    private static CsvDocument Doc(string text) =>
        CsvDocument.FromParse("t.csv", FileFormat.Csv, new TextEncoding(EncodingChoices.Utf8, false, 0),
            DelimitedParser.Parse(text, FileFormat.Csv));

    private static string Csv(CsvDocument doc) => DocumentWriter.WriteToString(doc, FileFormat.Csv);

    private const string Sample = "A,B,C,D\n1,\"2\",3,4\n5,6,\"7\",8\n";

    // ----- File → New -----

    [Fact]
    public void Blank_document_has_the_requested_size_and_is_not_dirty()
    {
        var doc = CsvDocument.CreateBlank("Untitled 1.csv", FileFormat.Csv, columns: 16, rows: 32);

        Assert.True(doc.IsNew);
        Assert.False(doc.IsDirty);
        Assert.Equal(16, doc.ColumnCount);
        Assert.Equal(16, doc.TitleRow.Count);
        Assert.Equal(32, doc.Rows.Count);
        Assert.All(doc.Rows, r => Assert.Equal(16, r.Count));
        Assert.Equal("Untitled 1.csv", doc.FileName);
        Assert.Equal("UTF-8", doc.Encoding.DisplayName);
    }

    [Fact]
    public void Blank_document_saves_as_empty_cells()
    {
        var doc = CsvDocument.CreateBlank("Untitled 1.csv", FileFormat.Csv, columns: 3, rows: 2);
        doc.History.Execute(EditCellsCommand.Create(doc, "Edit", [(doc.Rows[1], 2, "x")])!);
        Assert.Equal(",,\r\n,,\r\n,,x\r\n", Csv(doc));
    }

    // ----- Delete columns -----

    [Fact]
    public void Delete_columns_removes_them_from_titles_and_rows()
    {
        var doc = Doc(Sample);
        var cmd = new DeleteColumnsCommand(doc, [1, 3]);
        doc.History.Execute(cmd);

        Assert.Equal(2, doc.ColumnCount);
        Assert.Equal("A,C\n1,3\n5,\"7\"\n", Csv(doc).Replace("\r\n", "\n"));
        Assert.Equal([0, 2], cmd.ColumnMap);
        Assert.Equal("Delete 2 Columns", cmd.Name);
    }

    [Fact]
    public void Undoing_a_column_delete_restores_the_file_exactly()
    {
        var doc = Doc(Sample);
        string before = Csv(doc);
        var cmd = new DeleteColumnsCommand(doc, [0, 1]);
        doc.History.Execute(cmd);
        doc.History.Undo();

        Assert.Equal(before, Csv(doc));   // values and their original quoting
        Assert.Equal(4, doc.ColumnCount);
        Assert.Equal([-1, -1, 0, 1], cmd.ColumnMap);
        Assert.False(doc.IsDirty);

        doc.History.Redo();
        Assert.Equal("C,D\n3,4\n\"7\",8\n", Csv(doc).Replace("\r\n", "\n"));
    }

    [Fact]
    public void The_last_column_cannot_be_deleted()
    {
        var doc = Doc("A,B\n1,2\n");
        Assert.Throws<ArgumentException>(() => new DeleteColumnsCommand(doc, [0, 1]));
        Assert.Throws<ArgumentException>(() => new DeleteColumnsCommand(doc, [5]));
    }

    [Fact]
    public void Rows_deleted_after_a_column_delete_come_back_with_the_right_columns()
    {
        var doc = Doc(Sample);
        string before = Csv(doc);
        doc.History.Execute(new DeleteColumnsCommand(doc, [2]));
        doc.History.Execute(new DeleteRowsCommand(doc, [0]));
        doc.History.Undo();
        doc.History.Undo();
        Assert.Equal(before, Csv(doc));
    }

    // ----- Move columns -----

    [Theory]
    [InlineData(new[] { 0 }, 3, "B,C,A,D", new[] { 1, 2, 0, 3 })]
    [InlineData(new[] { 3 }, 0, "D,A,B,C", new[] { 3, 0, 1, 2 })]
    [InlineData(new[] { 0, 2 }, 4, "B,D,A,C", new[] { 1, 3, 0, 2 })]
    [InlineData(new[] { 1, 2 }, 0, "B,C,A,D", new[] { 1, 2, 0, 3 })]
    public void Move_columns_puts_them_together_in_front_of_the_target(int[] columns, int insertBefore, string titles, int[] map)
    {
        var doc = Doc(Sample);
        var cmd = new MoveColumnsCommand(doc, columns, insertBefore);
        doc.History.Execute(cmd);
        Assert.Equal(titles, string.Join(",", doc.TitleRow.Cells));
        Assert.Equal(map, cmd.ColumnMap);
    }

    [Fact]
    public void Moved_cells_keep_their_quoting_and_undo_restores_the_order()
    {
        var doc = Doc(Sample);
        string before = Csv(doc);
        doc.History.Execute(new MoveColumnsCommand(doc, [1], 4));
        Assert.Equal("A,C,D,B\n1,3,4,\"2\"\n5,\"7\",8,6\n", Csv(doc).Replace("\r\n", "\n"));

        doc.History.Undo();
        Assert.Equal(before, Csv(doc));
        Assert.False(doc.IsDirty);
    }

    [Fact]
    public void Dropping_a_column_where_it_is_does_nothing()
    {
        var doc = Doc(Sample);
        Assert.True(new MoveColumnsCommand(doc, [1], 1).IsNoOp);
        Assert.True(new MoveColumnsCommand(doc, [1], 2).IsNoOp);
        Assert.False(new MoveColumnsCommand(doc, [1], 3).IsNoOp);
    }

    [Fact]
    public void Undoing_a_cell_edit_made_before_a_column_move_finds_the_right_cell()
    {
        var doc = Doc(Sample);
        doc.History.Execute(EditCellsCommand.Create(doc, "Edit", [(doc.Rows[0], 0, "x")])!);
        doc.History.Execute(new MoveColumnsCommand(doc, [0], 4));
        doc.History.Undo();
        doc.History.Undo();
        Assert.Equal("1", doc.Rows[0][0]);
    }

    // ----- Growing to fit a paste -----

    [Fact]
    public void Paste_that_adds_rows_and_columns_is_one_undoable_step()
    {
        var doc = Doc("A,B\n1,2\n");
        string before = Csv(doc);

        var addColumns = new AppendColumnsCommand(doc, 2);
        var addRows = new AppendRowsCommand(1, columnCount: 4);
        var newRow = addRows.NewRows[0];
        var edits = EditCellsCommand.Create(doc, "Paste",
            [(doc.Rows[0], 3, "x"), (newRow, 0, "y"), (newRow, 3, "z")], columnCount: 4)!;
        var paste = new CompositeCommand("Paste", [addColumns, addRows, edits]);

        doc.History.Execute(paste);
        Assert.Equal(EditKind.Columns | EditKind.RowOrder | EditKind.Cells, paste.Kind);
        Assert.Equal(4, doc.ColumnCount);
        Assert.Equal("A,B,,\n1,2,,x\ny,,,z\n", Csv(doc).Replace("\r\n", "\n"));
        Assert.Equal([0, 1, -1, -1], paste.ColumnMap);

        doc.History.Undo();
        Assert.Equal(before, Csv(doc));
        Assert.Equal(2, doc.ColumnCount);
        Assert.Equal([0, 1], paste.ColumnMap);
        Assert.Equal("Paste", doc.History.RedoName);

        doc.History.Redo();
        Assert.Equal("A,B,,\n1,2,,x\ny,,,z\n", Csv(doc).Replace("\r\n", "\n"));
    }

    [Fact]
    public void Composite_column_map_follows_every_part()
    {
        var doc = Doc(Sample);
        var paste = new CompositeCommand("Both", [new MoveColumnsCommand(doc, [0], 4), new AppendColumnsCommand(doc, 1)]);
        doc.History.Execute(paste);
        Assert.Equal("B,C,D,A,", string.Join(",", doc.TitleRow.Cells));
        Assert.Equal([1, 2, 3, 0, -1], paste.ColumnMap);
        doc.History.Undo();
        Assert.Equal([3, 0, 1, 2], paste.ColumnMap);
    }

    [Fact]
    public void New_cells_in_an_all_quoted_row_are_quoted()
    {
        var doc = Doc("\"A\",\"B\"\n\"1\",\"2\"\n");
        doc.History.Execute(new AppendColumnsCommand(doc, 1));
        Assert.Equal("\"A\",\"B\",\"\"\n\"1\",\"2\",\"\"\n", Csv(doc).Replace("\r\n", "\n"));
    }

    // ----- Insert rows and columns -----

    private static string Lf(CsvDocument doc) => Csv(doc).Replace("\r\n", "\n");

    [Fact]
    public void Insert_column_goes_on_the_left_and_undoes_exactly()
    {
        var doc = Doc(Sample);
        var cmd = new InsertColumnsCommand(doc, 1);
        doc.History.Execute(cmd);

        Assert.Equal(5, doc.ColumnCount);
        Assert.Equal("A,,B,C,D\n1,,\"2\",3,4\n5,,6,\"7\",8\n", Lf(doc));
        Assert.Equal([0, -1, 1, 2, 3], cmd.ColumnMap);
        Assert.Equal([1], cmd.AffectedColumns);
        Assert.Equal("Insert Column", cmd.Name);

        doc.History.Undo();
        Assert.Equal(4, doc.ColumnCount);
        Assert.Equal(Sample, Lf(doc));
        Assert.Equal([0, 2, 3, 4], cmd.ColumnMap);
    }

    [Fact]
    public void Insert_column_at_the_start()
    {
        var doc = Doc(Sample);
        doc.History.Execute(new InsertColumnsCommand(doc, 0));
        Assert.StartsWith(",A,B,C,D\n,1,", Lf(doc));
    }

    [Fact]
    public void Insert_row_goes_above_and_undoes_exactly()
    {
        var doc = Doc(Sample);
        var cmd = new InsertRowsCommand(doc, 1);
        doc.History.Execute(cmd);

        Assert.Equal(3, doc.Rows.Count);
        Assert.Same(cmd.NewRows[0], doc.Rows[1]);
        Assert.Equal("A,B,C,D\n1,\"2\",3,4\n,,,\n5,6,\"7\",8\n", Lf(doc));
        Assert.Equal(cmd.NewRows, cmd.AffectedRows);

        doc.History.Undo();
        Assert.Equal(Sample, Lf(doc));
        doc.History.Redo();
        Assert.Same(cmd.NewRows[0], doc.Rows[1]);
    }

    [Fact]
    public void Insert_row_into_an_empty_document()
    {
        var doc = Doc("A,B\n");
        doc.History.Execute(new InsertRowsCommand(doc, 0));
        Assert.Single(doc.Rows);
        Assert.Equal(2, doc.Rows[0].Count);
    }
}
