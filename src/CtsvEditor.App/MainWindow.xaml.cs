using System.ComponentModel;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using CtsvEditor.Core;
using CtsvEditor.Core.Editing;
using CtsvEditor.Core.Writing;
using Microsoft.Win32;

namespace CtsvEditor.App;

/// <summary>Main window: opening and saving files, and building the grid. Editing and row dragging are in the other partial files.</summary>
public partial class MainWindow : Window
{
    private static readonly Brush TitleRowBackground = Freeze(new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0)));

    private readonly MainViewModel _vm = new();
    private RowsView? _rows;
    private double[] _columnWidths = [];
    private CsvDocument? _subscribedDoc;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _vm;
        _vm.PropertyChanged += Vm_PropertyChanged;

        foreach (var encoding in EncodingChoices.Menu)
        {
            var item = new MenuItem { Header = EncodingChoices.NameOf(encoding) };
            item.Click += async (_, _) =>
            {
                if (_vm.Document is { } doc && ConfirmSaveChanges()) await OpenFileAsync(doc.FilePath, encoding, confirm: false);
            };
            ReopenMenu.Items.Add(item);
        }

        _autoScrollTimer.Tick += AutoScrollTimer_Tick;
        InitDataFeatures();
    }

    private CsvDocument? Doc => _vm.Document;

    // ----- Opening files (R1) -----

    public async Task OpenFileAsync(string path, Encoding? encoding = null, bool confirm = true)
    {
        if (_vm.IsLoading) return;

        if (!FileFormats.IsSupported(path))
        {
            MessageBox.Show(this, new UnsupportedFileTypeException(path).Message, "Can't open this file",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (confirm && !ConfirmSaveChanges()) return;

        CsvDocument doc;
        try
        {
            CommitEdits();
            doc = await _vm.OpenAsync(Path.GetFullPath(path), encoding);
        }
        catch (Exception ex) when (IsFileError(ex) || ex is UnsupportedFileTypeException or OutOfMemoryException)
        {
            MessageBox.Show(this, $"Couldn't open \"{Path.GetFileName(path)}\".\n\n{ex.Message}", "Can't open this file",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        if (doc.UnclosedQuoteLine is int line)
        {
            MessageBox.Show(this,
                $"A quoted cell starting on line {line:N0} is never closed, so everything after it was read into that cell.",
                "Unclosed quote", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        if (doc.RaggedRows is { } report)
        {
            new ListMessageWindow("Inconsistent rows",
                $"Some rows in \"{doc.FileName}\" have a different number of columns.",
                report.Summary,
                report.Entries.Select(report.Describe).ToList()) { Owner = this }.ShowDialog();
        }
    }

    private async void Open_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Open CSV or TSV file",
            Filter = FileFormats.OpenDialogFilter,
            CheckFileExists = true,
        };
        if (Doc is { } doc) dialog.InitialDirectory = Path.GetDirectoryName(doc.FilePath);
        if (dialog.ShowDialog(this) == true) await OpenFileAsync(dialog.FileName);
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } files && FileFormats.IsSupported(files[0])
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private async void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
        {
            e.Handled = true;
            await OpenFileAsync(files[0]);
        }
    }

    private void Exit_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!ConfirmSaveChanges()) e.Cancel = true;
    }

    // ----- Saving (R8–R11) -----

    /// <summary>If there are unsaved changes, asks whether to save them. Returns false if the user cancels (or the save fails).</summary>
    private bool ConfirmSaveChanges()
    {
        CommitEdits();
        if (Doc is not { IsDirty: true } doc) return true;

        var answer = MessageBox.Show(this, $"Do you want to save changes to \"{doc.FileName}\"?", "CTSV Editor",
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        return answer switch
        {
            MessageBoxResult.Yes => SaveTo(doc.FilePath, doc.Format),
            MessageBoxResult.No => true,
            _ => false,
        };
    }

    private void HasDocument_CanExecute(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = Doc is not null && !_vm.IsLoading;

    private void Save_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (Doc is { } doc) SaveTo(doc.FilePath, doc.Format);
    }

    private void SaveAs_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (Doc is not { } doc) return;

        var dialog = new SaveFileDialog
        {
            Title = "Save As",
            Filter = "CSV file (*.csv)|*.csv|TSV file (*.tsv)|*.tsv",
            FilterIndex = doc.Format == FileFormat.Csv ? 1 : 2,
            FileName = Path.GetFileNameWithoutExtension(doc.FilePath),
            InitialDirectory = Path.GetDirectoryName(doc.FilePath),
            AddExtension = true,
            OverwritePrompt = true,
        };
        if (dialog.ShowDialog(this) != true) return;

        // R8: the "Save as type" choice sets the format. The dialog updates the file name's extension to
        // match when the type changes, so a .csv/.tsv extension on the result is the user's final choice
        // (including one they typed themselves). Any other extension is replaced to match the type.
        string path = dialog.FileName;
        string inner = Path.GetFileNameWithoutExtension(path);
        bool doubled = FileFormats.FromPath(path) is not null && FileFormats.FromPath(inner) is not null;
        if (doubled) path = Path.Combine(Path.GetDirectoryName(path)!, inner);   // "name.tsv.csv" → keep the typed "name.tsv"
        var format = FileFormats.FromPath(path) ?? (dialog.FilterIndex == 2 ? FileFormat.Tsv : FileFormat.Csv);
        string ext = format == FileFormat.Csv ? ".csv" : ".tsv";
        if (doubled && File.Exists(path) && MessageBox.Show(this,
                $"\"{Path.GetFileName(path)}\" already exists.\nDo you want to replace it?",
                "Confirm Save As", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;
        if (!string.Equals(Path.GetExtension(path), ext, StringComparison.OrdinalIgnoreCase))
        {
            path = Path.ChangeExtension(path, ext);
            if (File.Exists(path) && MessageBox.Show(this, $"\"{Path.GetFileName(path)}\" already exists.\nDo you want to replace it?",
                    "Confirm Save As", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
        }

        SaveTo(path, format);
    }

    /// <summary>Saves the document to a path and format. Returns true on success.</summary>
    private bool SaveTo(string path, FileFormat format)
    {
        if (Doc is not { } doc) return false;
        CommitEdits();
        bool converting = format != doc.Format;

        // R11: a tab or line break inside a cell would break a TSV file.
        if (format == FileFormat.Tsv)
        {
            var problems = TsvSafety.FindProblemCells(doc);
            if (problems.Count > 0)
            {
                string what = problems.Count == 1 ? "1 cell contains" : $"{problems.Count:N0} cells contain";
                var dialog = new ListMessageWindow("Tabs or line breaks in cells",
                    $"{what} a tab or line break, which would break a TSV file.",
                    "To save as TSV, each tab and line break in these cells will be replaced with a space. " +
                    (converting
                        ? $"Your original {doc.Format.DisplayName()} file is not changed."
                        : "You can undo this afterwards."),
                    problems.Select(p => p.Describe()).ToList(),
                    primaryText: "_Replace with Spaces and Save", cancelText: "Cancel") { Owner = this };
                if (dialog.ShowDialog() != true) return false;
                if (TsvSafety.CreateReplaceCommand(doc) is { } replace) doc.History.Execute(replace);
            }
        }

        var encoding = doc.Encoding;
        while (true)
        {
            try
            {
                Mouse.OverrideCursor = Cursors.Wait;
                DocumentWriter.Save(doc, path, format, encoding);
                break;
            }
            catch (EncoderFallbackException)
            {
                Mouse.OverrideCursor = null;
                var answer = MessageBox.Show(this,
                    $"Some characters can't be stored in this file's encoding ({encoding.DisplayName}).\n\n" +
                    "Save the file as UTF-8 instead? (UTF-8 can store any character.)",
                    "Save", MessageBoxButton.OKCancel, MessageBoxImage.Warning);
                if (answer != MessageBoxResult.OK) return false;
                encoding = new TextEncoding(EncodingChoices.Utf8, HasBom: false, BomLength: 0);
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                Mouse.OverrideCursor = null;
                MessageBox.Show(this, $"Couldn't save \"{Path.GetFileName(path)}\".\n\n{ex.Message}", "Save failed",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }
        }

        if (converting)
        {
            // The file now has different quoting rules; reload it so the grid shows exactly what was saved.
            _ = ReloadAfterConversionAsync(path, format);
            return true;
        }

        doc.FilePath = path;
        doc.Encoding = encoding;
        doc.MarkSaved();
        _vm.RefreshDocumentState();
        _vm.StatusMessage = $"Saved {doc.FileName}";
        return true;
    }

    private async Task ReloadAfterConversionAsync(string path, FileFormat format)
    {
        await OpenFileAsync(path, confirm: false);
        _vm.StatusMessage = $"Saved as {format.DisplayName()}. Undo history starts fresh for the new file.";
    }

    private static bool IsFileError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException
           or System.Security.SecurityException;

    // ----- Grid (R3, R3a, R4) -----

    private void Vm_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.Document):
                if (_subscribedDoc is not null) _subscribedDoc.History.Changed -= History_Changed;
                _subscribedDoc = Doc;
                if (Doc is not null) Doc.History.Changed += History_Changed;
                _columnWidths = Doc is { } doc ? EstimateColumnWidths(doc) : [];
                ResetDataFeatures();
                RebuildGrid();
                break;
            case nameof(MainViewModel.FreezeTopRow):
                CommitEdits();
                RebuildGrid();
                break;
            case nameof(MainViewModel.FreezeFirstColumn):
                ApplyFrozenColumns();
                break;
        }
    }

    /// <summary>
    /// With "Freeze top row" on, the title row is the grid's column header, which never scrolls.
    /// With it off, the headers show column letters and the title row is the first (scrolling) row.
    /// </summary>
    private void RebuildGrid()
    {
        Grid.ItemsSource = null;
        Grid.Columns.Clear();
        _rows = null;

        if (Doc is not { } doc) return;

        for (int i = 0; i < doc.ColumnCount; i++)
        {
            Grid.Columns.Add(new CsvTextColumn(i, doc.LineBreak) { Width = new DataGridLength(_columnWidths[i]) });
        }
        UpdateColumnHeaders();

        _rows = new RowsView(doc, titleInline: !_vm.FreezeTopRow, _visibleRows);
        _vm.VisibleRowCount = _rows.IsFiltered ? _rows.DataCount : null;
        int digits = Math.Max(2, doc.Rows.Count.ToString("N0").Length);
        Grid.RowHeaderWidth = digits * 7 + 20;
        ApplyFrozenColumns();
        Grid.ItemsSource = _rows;
    }

    private void UpdateColumnHeaders()
    {
        if (Doc is not { } doc) return;
        foreach (var column in Grid.Columns.OfType<CsvTextColumn>())
            column.Header = HeaderContent(column.ColumnIndex,
                _vm.FreezeTopRow ? doc.TitleRow[column.ColumnIndex] : ColumnNames.Letter(column.ColumnIndex));
    }

    private void ApplyFrozenColumns() =>
        Grid.FrozenColumnCount = _vm.FreezeFirstColumn && Grid.Columns.Count > 0 ? 1 : 0;

    private void Grid_LoadingRow(object? sender, DataGridRowEventArgs e)
    {
        // Rows are recycled while scrolling, so every property set here must be set (or cleared) every time.
        bool titleInline = _rows?.TitleInline == true;
        bool isTitle = titleInline && _rows!.IsTitle(e.Row.Item);
        // The row number is the row's place in the file, which differs from its grid position when filtered.
        e.Row.Header = isTitle || _rows?.DocIndexOfView(e.Row.GetIndex()) is not int docIndex ? "" : (docIndex + 1).ToString("N0");
        if (isTitle)
        {
            e.Row.FontWeight = FontWeights.SemiBold;
            e.Row.Background = TitleRowBackground;
        }
        else
        {
            e.Row.ClearValue(FontWeightProperty);
            e.Row.ClearValue(BackgroundProperty);
        }
    }

    private static double[] EstimateColumnWidths(CsvDocument doc)
    {
        const double charWidth = 7.0, padding = 16, min = 50, max = 320;
        var longest = new int[doc.ColumnCount];
        void Measure(CsvRow row)
        {
            for (int c = 0; c < doc.ColumnCount; c++)
            {
                var text = row[c];
                int nl = text.IndexOfAny(['\r', '\n']);
                int len = nl >= 0 ? nl : text.Length;
                if (len > longest[c]) longest[c] = len;
            }
        }

        Measure(doc.TitleRow);
        foreach (var row in doc.Rows.Take(200)) Measure(row);
        return longest.Select(l => Math.Clamp(l * charWidth + padding, min, max)).ToArray();
    }

    private static Brush Freeze(Brush b)
    {
        b.Freeze();
        return b;
    }
}
