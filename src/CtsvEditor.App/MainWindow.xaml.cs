using System.ComponentModel;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CtsvEditor.Core;
using CtsvEditor.Core.Writing;
using Microsoft.Win32;

namespace CtsvEditor.App;

/// <summary>
/// Main window: opening and saving files, and building the grid. Tabs, editing, row dragging and the
/// data features are in the other partial files.
/// </summary>
public partial class MainWindow : Window
{
    private readonly MainViewModel _vm = new();
    private readonly AppSettings _settings = AppSettings.Load();
    private RowsView? _rows;
    private CsvDocument? _subscribedDoc;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _vm;
        _vm.PropertyChanging += Vm_PropertyChanging;
        _vm.PropertyChanged += Vm_PropertyChanged;

        foreach (var encoding in EncodingChoices.Menu)
        {
            var item = new MenuItem { Header = EncodingChoices.NameOf(encoding) };
            item.Click += async (_, _) =>
            {
                if (_vm.SelectedTab is { Document.IsNew: false } tab && ConfirmSaveChanges())
                    await OpenFileAsync(tab.Document.FilePath, encoding, into: tab);
            };
            ReopenMenu.Items.Add(item);
        }

        _autoScrollTimer.Tick += AutoScrollTimer_Tick;
        InitDataFeatures();
        InitTabsAndSettings();
    }

    private CsvDocument? Doc => _vm.Document;

    // ----- Opening files (R1) -----

    /// <summary>
    /// Opens a file in a new tab, or switches to its tab if it is already open. With <paramref name="into"/>,
    /// loads it into that tab instead (reopening with another encoding, or reloading after a change).
    /// </summary>
    public async Task OpenFileAsync(string path, Encoding? encoding = null, DocumentTab? into = null)
    {
        if (_vm.IsLoading) return;

        if (!FileFormats.IsSupported(path))
        {
            MessageBox.Show(this, new UnsupportedFileTypeException(path).Message, "Can't open this file",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            MessageBox.Show(this, $"Couldn't open \"{path}\".\n\n{ex.Message}", "Can't open this file",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        if (into is null && FindTab(fullPath) is { } open)
        {
            _vm.SelectedTab = open;
            return;
        }

        CsvDocument doc;
        try
        {
            CommitEdits();
            doc = await _vm.LoadAsync(fullPath, encoding, EncodingChoices.Fallback(_settings.FallbackCodePage));
        }
        catch (Exception ex) when (IsFileError(ex) || ex is UnsupportedFileTypeException or OutOfMemoryException)
        {
            if (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                _settings.RemoveRecent(fullPath);
                _settings.Save();
            }
            MessageBox.Show(this, $"Couldn't open \"{Path.GetFileName(fullPath)}\".\n\n{ex.Message}", "Can't open this file",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        if (into is not null && _vm.Tabs.Contains(into))
        {
            into.Replace(doc);
            into.TrackFile();
            _vm.SelectedTab = into;
        }
        else
        {
            var tab = new DocumentTab(doc);
            tab.FileTouched += Tab_FileTouched;
            tab.TrackFile();
            _vm.Tabs.Add(tab);
            _vm.SelectedTab = tab;
        }
        _settings.AddRecent(fullPath);
        _settings.Save();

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

    // ----- New document -----

    /// <summary>Size of a document made with File → New.</summary>
    private const int NewDocumentColumns = 16, NewDocumentRows = 32;

    private int _untitledCount;

    /// <summary>File → New: a blank CSV document in a new tab. Save asks where to put it (and can save it as TSV).</summary>
    private void New_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (_vm.IsLoading) return;
        CommitEdits();
        var doc = CsvDocument.CreateBlank($"Untitled {++_untitledCount}.csv", FileFormat.Csv, NewDocumentColumns, NewDocumentRows);
        var tab = new DocumentTab(doc);
        _vm.Tabs.Add(tab);
        _vm.SelectedTab = tab;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
        {
            if (_vm.SelectedTab != tab || _rows is null || _rows.Count == 0) return;
            SelectCell(_rows.TitleInline ? 1 : 0, 0);
            FocusCurrentCell();   // so typing goes straight into cell A1
        });
        _vm.StatusMessage = $"New document: {NewDocumentColumns} columns × {NewDocumentRows} rows. It grows to fit anything you paste.";
    }

    /// <summary>Folder to start file dialogs in: the shown file's, or the dialog's default for a new document.</summary>
    private string? CurrentFolder() => Doc is { IsNew: false } doc ? Path.GetDirectoryName(doc.FilePath) : null;

    private async Task OpenFilesAsync(IEnumerable<string> paths)
    {
        foreach (var path in paths) await OpenFileAsync(path);
    }

    private async void Open_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Open CSV or TSV files",
            Filter = FileFormats.OpenDialogFilter,
            CheckFileExists = true,
            Multiselect = true,
        };
        if (CurrentFolder() is { } folder) dialog.InitialDirectory = folder;
        if (dialog.ShowDialog(this) == true) await OpenFilesAsync(dialog.FileNames);
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Any(FileFormats.IsSupported)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private async void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
        {
            e.Handled = true;
            // Unsupported files among several are skipped quietly; a single one gets the explanation.
            var supported = files.Where(FileFormats.IsSupported).ToList();
            await OpenFilesAsync(supported.Count > 0 ? supported : files.Take(1));
        }
    }

    private void Exit_Click(object sender, RoutedEventArgs e) => Close();

    private void About_Click(object sender, RoutedEventArgs e) => new AboutWindow { Owner = this }.ShowDialog();

    /// <summary>The chevron at the right of the menu bar: hides or shows the toolbar.</summary>
    private void ToggleToolbar_Click(object sender, RoutedEventArgs e) => _vm.ShowToolbar = !_vm.ShowToolbar;

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        // Ask about each file with unsaved changes, showing its tab while asking.
        foreach (var tab in _vm.Tabs.ToList())
        {
            CommitEdits();
            if (!tab.Document.IsDirty) continue;
            _vm.SelectedTab = tab;
            if (!ConfirmSaveChanges())
            {
                e.Cancel = true;
                return;
            }
        }
        SaveWindowSettings();
        foreach (var tab in _vm.Tabs) tab.Dispose();
    }

    // ----- Saving (R8–R11) -----

    /// <summary>If the shown file has unsaved changes, asks whether to save them. Returns false if the user cancels (or the save fails).</summary>
    private bool ConfirmSaveChanges()
    {
        CommitEdits();
        if (Doc is not { IsDirty: true } doc) return true;

        var answer = MessageBox.Show(this, $"Do you want to save changes to \"{doc.FileName}\"?", "CTSV Editor",
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        return answer switch
        {
            MessageBoxResult.Yes => Save(doc),
            MessageBoxResult.No => true,
            _ => false,
        };
    }

    private void HasDocument_CanExecute(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = Doc is not null && !_vm.IsLoading;

    private void Save_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (Doc is { } doc) Save(doc);
    }

    /// <summary>Saves the shown document: in place, or, for a new document that has no file yet, through Save As.</summary>
    private bool Save(CsvDocument doc) => doc.IsNew ? SaveAs() : SaveTo(doc.FilePath, doc.Format);

    private void SaveAs_Executed(object sender, ExecutedRoutedEventArgs e) => SaveAs();

    /// <summary>Asks for a file name and type, then saves. Returns true if the file was saved.</summary>
    private bool SaveAs()
    {
        if (Doc is not { } doc) return false;

        var dialog = new SaveFileDialog
        {
            Title = "Save As",
            Filter = "CSV file (*.csv)|*.csv|TSV file (*.tsv)|*.tsv",
            FilterIndex = doc.Format == FileFormat.Csv ? 1 : 2,
            FileName = Path.GetFileNameWithoutExtension(doc.FilePath),
            AddExtension = true,
            OverwritePrompt = true,
        };
        if (CurrentFolder() is { } folder) dialog.InitialDirectory = folder;
        if (dialog.ShowDialog(this) != true) return false;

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
            return false;
        if (!string.Equals(Path.GetExtension(path), ext, StringComparison.OrdinalIgnoreCase))
        {
            path = Path.ChangeExtension(path, ext);
            if (File.Exists(path) && MessageBox.Show(this, $"\"{Path.GetFileName(path)}\" already exists.\nDo you want to replace it?",
                    "Confirm Save As", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return false;
        }

        if (FindTab(path) is { } other && other != _vm.SelectedTab)
        {
            MessageBox.Show(this, $"\"{Path.GetFileName(path)}\" is open in another tab. Close that tab first, or choose another name.",
                "Save As", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }

        if (!SaveTo(path, format)) return false;
        _settings.AddRecent(Path.GetFullPath(path));
        _settings.Save();
        return true;
    }

    /// <summary>Saves the shown document to a path and format. Returns true on success.</summary>
    private bool SaveTo(string path, FileFormat format)
    {
        if (Doc is not { } doc || _vm.SelectedTab is not { } tab) return false;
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
            _ = ReloadAfterConversionAsync(path, format, tab);
            return true;
        }

        doc.FilePath = Path.GetFullPath(path);
        doc.IsNew = false;
        doc.Encoding = encoding;
        doc.MarkSaved();
        tab.TrackFile();   // our own write isn't a change "outside the app"
        _vm.RefreshDocumentState();
        _vm.StatusMessage = $"Saved {doc.FileName}";
        return true;
    }

    private async Task ReloadAfterConversionAsync(string path, FileFormat format, DocumentTab tab)
    {
        await OpenFileAsync(path, into: tab);
        _vm.StatusMessage = $"Saved as {format.DisplayName()}. Undo history starts fresh for the new file.";
    }

    private static bool IsFileError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException
           or System.Security.SecurityException;

    // ----- Grid (R3, R3a, R4) -----

    private void Vm_PropertyChanging(object? sender, PropertyChangingEventArgs e)
    {
        // Leaving a tab: finish any edit and remember how it was being viewed.
        if (e.PropertyName == nameof(MainViewModel.SelectedTab))
        {
            CommitEdits();
            SaveViewState();
        }
    }

    private void Vm_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.Document):
                if (_subscribedDoc is not null) _subscribedDoc.History.Changed -= History_Changed;
                _subscribedDoc = Doc;
                if (Doc is { } doc)
                {
                    doc.History.Changed += History_Changed;
                    if (_vm.SelectedTab is { } tab && tab.ColumnWidths.Length != doc.ColumnCount)
                        tab.ColumnWidths = EstimateColumnWidths(doc);
                }
                RebuildGrid();
                RestoreViewState();
                OnDocumentShown();
                break;
            case nameof(MainViewModel.FreezeTopRow):
                CommitEdits();
                ApplyGridStyles();   // header text size depends on whether the title row is frozen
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
        SaveColumnWidths();
        Grid.ItemsSource = null;
        Grid.Columns.Clear();
        _rows = null;
        _vm.VisibleRowCount = null;

        if (Doc is not { } doc || _vm.SelectedTab is not { } tab) return;

        for (int i = 0; i < doc.ColumnCount; i++)
        {
            Grid.Columns.Add(new CsvTextColumn(i, doc.LineBreak) { Width = new DataGridLength(tab.ColumnWidths[i]) });
        }
        UpdateColumnHeaders();

        _rows = new RowsView(doc, titleInline: !_vm.FreezeTopRow, VisibleRows);
        _vm.VisibleRowCount = _rows.IsFiltered ? _rows.DataCount : null;
        UpdateRowHeaderWidth();
        ApplyFrozenColumns();
        Grid.ItemsSource = _rows;
    }

    /// <summary>Keeps column widths the user dragged when the grid is rebuilt (filters, freeze, tab switch).</summary>
    private void SaveColumnWidths()
    {
        if (_rows is null || _vm.SelectedTab is not { } tab || !ReferenceEquals(_rows.Document, tab.Document)) return;
        var columns = Grid.Columns.OfType<CsvTextColumn>().ToList();
        if (columns.Count != tab.ColumnWidths.Length) return;
        foreach (var c in columns)
            if (c.ActualWidth > 0) tab.ColumnWidths[c.ColumnIndex] = c.ActualWidth;
    }

    private void UpdateRowHeaderWidth()
    {
        if (Doc is not { } doc) return;
        int digits = Math.Max(2, doc.Rows.Count.ToString("N0").Length);
        Grid.RowHeaderWidth = Math.Ceiling(digits * Grid.FontSize * 0.6 + 20);
    }

    private void UpdateColumnHeaders()
    {
        if (Doc is not { } doc) return;
        foreach (var column in Grid.Columns.OfType<CsvTextColumn>())
        {
            int c = column.ColumnIndex;
            string letter = ColumnNames.Letter(c);
            // A blank title shows its column letter, dimmed, so the header isn't empty (e.g. in a new document).
            column.Header = !_vm.FreezeTopRow ? HeaderContent(c, letter)
                : string.IsNullOrEmpty(doc.TitleRow[c]) ? HeaderContent(c, letter, placeholder: true)
                : HeaderContent(c, doc.TitleRow[c]);
        }
    }

    /// <summary>Freezes (or unfreezes) the first column, showing its text a bit larger while frozen.</summary>
    private void ApplyFrozenColumns()
    {
        bool frozen = _vm.FreezeFirstColumn && Grid.Columns.Count > 0;
        Grid.FrozenColumnCount = frozen ? 1 : 0;
        foreach (var column in Grid.Columns.OfType<CsvTextColumn>())
            column.CellStyle = frozen && column.ColumnIndex == 0 ? _frozenCellStyle : null;
        // Rows tall enough for the larger text when the first column is frozen (22 at the default size).
        Grid.MinRowHeight = Math.Round((frozen ? FrozenFontSize : Grid.FontSize) * 1.5 + 4);
    }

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
            e.Row.SetResourceReference(BackgroundProperty, ThemeKeys.TitleRowBackground);
        }
        else
        {
            e.Row.ClearValue(FontWeightProperty);
            e.Row.ClearValue(BackgroundProperty);
        }
    }

    private double[] EstimateColumnWidths(CsvDocument doc)
    {
        double charWidth = Grid.FontSize * 0.58, padding = 16, min = 50, max = 320 * Grid.FontSize / AppSettings.DefaultFontSize;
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

        foreach (var row in doc.Rows.Take(200)) Measure(row);

        // Titles are semi-bold, and larger when the top row is frozen; they also leave room for the sort/filter mark.
        double titleCharWidth = (_vm.FreezeTopRow ? FrozenFontSize : Grid.FontSize) * 0.64, titlePadding = padding + 10;
        return longest.Select((l, c) =>
        {
            var title = doc.TitleRow[c];
            int nl = title.IndexOfAny(['\r', '\n']);
            if (l == 0 && title.Length == 0) return Math.Round(80 * Grid.FontSize / AppSettings.DefaultFontSize);   // a blank column
            double titleWidth = (nl >= 0 ? nl : title.Length) * titleCharWidth + titlePadding;
            return Math.Clamp(Math.Max(l * charWidth + padding, titleWidth), min, max);
        }).ToArray();
    }
}
