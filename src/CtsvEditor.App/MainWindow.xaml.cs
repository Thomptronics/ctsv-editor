using System.ComponentModel;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using CtsvEditor.Core;
using Microsoft.Win32;

namespace CtsvEditor.App;

public partial class MainWindow : Window
{
    private static readonly Brush TitleRowBackground = Freeze(new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0)));

    private readonly MainViewModel _vm = new();
    private IList<CsvRow> _items = [];
    private double[] _columnWidths = [];

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _vm;
        _vm.PropertyChanged += Vm_PropertyChanged;
        Grid.RowHeight = 22;

        foreach (var encoding in EncodingChoices.Menu)
        {
            var item = new MenuItem { Header = EncodingChoices.NameOf(encoding) };
            item.Click += async (_, _) =>
            {
                if (_vm.Document is { } doc) await OpenFileAsync(doc.FilePath, encoding);
            };
            ReopenMenu.Items.Add(item);
        }
    }

    // ----- Opening files (R1) -----

    public async Task OpenFileAsync(string path, Encoding? encoding = null)
    {
        if (_vm.IsLoading) return;

        if (!FileFormats.IsSupported(path))
        {
            MessageBox.Show(this, new UnsupportedFileTypeException(path).Message, "Can't open this file",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        CsvDocument doc;
        try
        {
            doc = await _vm.OpenAsync(Path.GetFullPath(path), encoding);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or UnsupportedFileTypeException
                                       or ArgumentException or NotSupportedException or OutOfMemoryException)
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
            new RaggedRowsWindow(report, doc.FileName) { Owner = this }.ShowDialog();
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
        if (_vm.Document is { } doc) dialog.InitialDirectory = Path.GetDirectoryName(doc.FilePath);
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

    // ----- Grid (R3, R3a, R4) -----

    private void Vm_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.Document):
                _columnWidths = _vm.Document is { } doc ? EstimateColumnWidths(doc) : [];
                RebuildGrid();
                break;
            case nameof(MainViewModel.FreezeTopRow):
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

        var doc = _vm.Document;
        if (doc is null)
        {
            _items = [];
            return;
        }

        bool titlesInHeader = _vm.FreezeTopRow;
        for (int i = 0; i < doc.ColumnCount; i++)
        {
            Grid.Columns.Add(new DataGridTextColumn
            {
                Header = titlesInHeader ? doc.TitleRow[i] : ColumnNames.Letter(i),
                Binding = new Binding($"[{i}]") { Mode = BindingMode.OneWay, Converter = CellDisplayConverter.Instance },
                Width = new DataGridLength(_columnWidths[i]),
            });
        }

        if (titlesInHeader)
        {
            _items = doc.Rows;
        }
        else
        {
            var items = new List<CsvRow>(doc.Rows.Count + 1) { doc.TitleRow };
            items.AddRange(doc.Rows);
            _items = items;
        }

        int digits = Math.Max(2, doc.Rows.Count.ToString().Length);
        Grid.RowHeaderWidth = digits * 8 + 16;
        ApplyFrozenColumns();
        Grid.ItemsSource = _items;
    }

    private void ApplyFrozenColumns() =>
        Grid.FrozenColumnCount = _vm.FreezeFirstColumn && Grid.Columns.Count > 0 ? 1 : 0;

    private void Grid_LoadingRow(object? sender, DataGridRowEventArgs e)
    {
        // Rows are recycled while scrolling, so every property set here must be set (or cleared) every time.
        bool titleInline = !_vm.FreezeTopRow;
        bool isTitle = titleInline && ReferenceEquals(e.Row.Item, _vm.Document?.TitleRow);
        int index = e.Row.GetIndex();

        e.Row.Header = isTitle ? "" : (titleInline ? index : index + 1).ToString("N0");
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

    // ----- Copy as plain text -----

    private void Copy_CanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = Grid.SelectedCells.Count > 0;
        e.Handled = true;
    }

    /// <summary>Copies the selected cells as tab-separated plain text, which pastes cleanly into Excel.</summary>
    private void Copy_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        e.Handled = true;
        var selected = Grid.SelectedCells;
        if (selected.Count == 0) return;

        var cellSet = new HashSet<(object Item, int Column)>();
        var rowSet = new HashSet<object>();
        var columns = new SortedSet<int>();
        foreach (var cell in selected)
        {
            int col = cell.Column.DisplayIndex;
            cellSet.Add((cell.Item, col));
            rowSet.Add(cell.Item);
            columns.Add(col);
        }

        var sb = new StringBuilder();
        foreach (var row in _items)   // one pass keeps rows in grid order
        {
            if (!rowSet.Contains(row)) continue;
            bool first = true;
            foreach (int col in columns)
            {
                if (!first) sb.Append('\t');
                first = false;
                if (cellSet.Contains((row, col))) AppendClipboardCell(sb, row[col]);
            }
            sb.Append("\r\n");
        }

        try
        {
            Clipboard.SetText(sb.ToString(), TextDataFormat.UnicodeText);
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            MessageBox.Show(this, "The clipboard is in use by another program. Please try again.", "Copy",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private static void AppendClipboardCell(StringBuilder sb, string value)
    {
        if (value.AsSpan().IndexOfAny("\t\r\n\"") < 0)
        {
            sb.Append(value);
            return;
        }
        sb.Append('"').Append(value.Replace("\"", "\"\"")).Append('"');
    }

    private static Brush Freeze(Brush b)
    {
        b.Freeze();
        return b;
    }
}
