using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CtsvEditor.Core;

namespace CtsvEditor.App;

/// <summary>Phase 4: tabs, changes made outside the app, recent files, zoom and saved preferences.</summary>
public partial class MainWindow
{
    private readonly DispatcherTimer _fileCheckTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private bool _checkingFile;

    private void InitTabsAndSettings()
    {
        if (_settings.RememberFreeze)
        {
            _vm.FreezeTopRow = _settings.FreezeTopRow;
            _vm.FreezeFirstColumn = _settings.FreezeFirstColumn;
        }
        _vm.ShowToolbar = _settings.ShowToolbar;
        ApplyGridFont();
        ThemeManager.Changed += (_, _) => ApplyGridStyles();

        _fileCheckTimer.Tick += (_, _) =>
        {
            _fileCheckTimer.Stop();
            CheckExternalChange();
        };
        Activated += (_, _) => CheckExternalChange();
        Grid.PreviewMouseWheel += Grid_PreviewMouseWheel;
    }

    private DocumentTab? FindTab(string path)
    {
        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            return null;
        }
        return _vm.Tabs.FirstOrDefault(t => string.Equals(t.Document.FilePath, full, StringComparison.OrdinalIgnoreCase));
    }

    // ----- Tabs -----

    /// <summary>Remembers the shown tab's column widths, current cell and scroll position.</summary>
    private void SaveViewState()
    {
        if (_vm.SelectedTab is not { } tab || _rows is null || !ReferenceEquals(_rows.Document, tab.Document)) return;
        SaveColumnWidths();
        tab.CurrentRow = Grid.CurrentCell.Item as CsvRow;
        tab.CurrentColumn = (Grid.CurrentCell.Column as CsvTextColumn)?.ColumnIndex ?? 0;
        if (FindDescendant<ScrollViewer>(Grid) is { } scroller)
        {
            tab.VerticalOffset = scroller.VerticalOffset;
            tab.HorizontalOffset = scroller.HorizontalOffset;
        }
    }

    /// <summary>Puts back the shown tab's current cell and scroll position once the grid has been laid out.</summary>
    private void RestoreViewState()
    {
        if (_vm.SelectedTab is not { } tab) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (_vm.SelectedTab != tab || _rows is null) return;
            if (FindDescendant<ScrollViewer>(Grid) is { } scroller)
            {
                scroller.ScrollToVerticalOffset(tab.VerticalOffset);
                scroller.ScrollToHorizontalOffset(tab.HorizontalOffset);
            }
            if (tab.CurrentRow is { } row && _rows.IndexOf(row) >= 0 && ColumnAt(tab.CurrentColumn) is { } col)
                Grid.CurrentCell = new DataGridCellInfo(row, col);
            CheckExternalChange();
        });
    }

    private void HasTabs_CanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = _vm.SelectedTab is not null && !_vm.IsLoading;
        e.Handled = true;
    }

    private void CloseTab_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if ((e.Parameter as DocumentTab ?? _vm.SelectedTab) is { } tab) CloseTab(tab);
    }

    private void TabCloseButton_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is DocumentTab tab) CloseTab(tab);
        e.Handled = true;
    }

    private void TabStrip_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        // Middle-click closes a tab, as in browsers.
        if (e.ChangedButton == MouseButton.Middle && FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject) is { DataContext: DocumentTab tab })
        {
            CloseTab(tab);
            e.Handled = true;
        }
    }

    /// <summary>Closes a tab, asking about unsaved changes first. Returns false if the user cancels.</summary>
    private bool CloseTab(DocumentTab tab)
    {
        if (_vm.IsLoading) return false;
        CommitEdits();
        if (tab.Document.IsDirty)
        {
            _vm.SelectedTab = tab;   // show the file being asked about
            if (!ConfirmSaveChanges()) return false;
        }

        int index = _vm.Tabs.IndexOf(tab);
        if (_vm.SelectedTab == tab)
            _vm.SelectedTab = _vm.Tabs.Count > 1 ? _vm.Tabs[index == _vm.Tabs.Count - 1 ? index - 1 : index + 1] : null;
        _vm.Tabs.Remove(tab);
        tab.FileTouched -= Tab_FileTouched;
        tab.Dispose();
        return true;
    }

    private void NextTab_Executed(object sender, ExecutedRoutedEventArgs e) => SwitchTab(+1);

    private void PreviousTab_Executed(object sender, ExecutedRoutedEventArgs e) => SwitchTab(-1);

    private void SwitchTab(int step)
    {
        int count = _vm.Tabs.Count;
        if (count < 2 || _vm.SelectedTab is not { } tab) return;
        int index = _vm.Tabs.IndexOf(tab);
        _vm.SelectedTab = _vm.Tabs[((index + step) % count + count) % count];
        Grid.Focus();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Ctrl+Tab / Ctrl+Shift+Tab switch tabs (the grid would otherwise use Tab to move between cells).
        if (e.Key == Key.Tab && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            SwitchTab(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : +1);
            e.Handled = true;
        }
    }

    // ----- Changes made outside the app -----

    private void Tab_FileTouched(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(() =>
        {
            _fileCheckTimer.Stop();   // wait until the other program has finished writing
            _fileCheckTimer.Start();
        });

    /// <summary>
    /// If the shown file changed on disk since it was loaded or saved here, offers to reload it. Other tabs are
    /// checked when they are shown. Only asks while this window is active, so it never interrupts a dialog.
    /// </summary>
    private async void CheckExternalChange()
    {
        if (_checkingFile || !IsActive || _vm.IsLoading || _vm.SelectedTab is not { Document.IsNew: false } tab) return;
        var now = FileStamp.Of(tab.Document.FilePath);
        if (now == tab.Stamp) return;

        _checkingFile = true;
        try
        {
            tab.Stamp = now;   // ask once per change
            string name = tab.Document.FileName;
            if (now == FileStamp.Missing)
            {
                _vm.StatusMessage = $"\"{name}\" was moved or deleted outside CTSV Editor. Save to write it again.";
                return;
            }

            CommitEdits();
            string question = $"\"{name}\" was changed by another program.\n\nReload it?";
            if (tab.Document.IsDirty) question += "\n\nReloading discards the changes you haven't saved here.";
            var answer = MessageBox.Show(this, question, "File changed", MessageBoxButton.YesNo,
                tab.Document.IsDirty ? MessageBoxImage.Warning : MessageBoxImage.Question);
            if (answer == MessageBoxResult.Yes)
            {
                await OpenFileAsync(tab.Document.FilePath, into: tab);
                _vm.StatusMessage = $"Reloaded {name}.";
            }
        }
        finally
        {
            _checkingFile = false;
        }
    }

    // ----- Recent files -----

    private void FileMenu_SubmenuOpened(object sender, RoutedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, FileMenu)) return;
        ReopenMenu.IsEnabled = Doc is { IsNew: false } && !_vm.IsLoading;   // a new document has no file to reread
        RecentMenu.Items.Clear();
        int n = 0;
        foreach (var path in _settings.RecentFiles)
        {
            n++;
            var item = new MenuItem
            {
                // Underscores in the path would be read as access keys, so double them.
                Header = $"{(n < 10 ? "_" : "")}{n} {path.Replace("_", "__")}",
                ToolTip = path,
            };
            item.Click += async (_, _) => await OpenFileAsync(path);
            RecentMenu.Items.Add(item);
        }
        if (n > 0)
        {
            RecentMenu.Items.Add(new Separator());
            var clear = new MenuItem { Header = "_Clear Recent Files" };
            clear.Click += (_, _) =>
            {
                _settings.RecentFiles.Clear();
                _settings.Save();
            };
            RecentMenu.Items.Add(clear);
        }
        RecentMenu.IsEnabled = n > 0;
    }

    // ----- Zoom and font -----

    private void ZoomIn_Executed(object sender, ExecutedRoutedEventArgs e) => Zoom(+1);

    private void ZoomOut_Executed(object sender, ExecutedRoutedEventArgs e) => Zoom(-1);

    private void ZoomReset_Executed(object sender, ExecutedRoutedEventArgs e) => SetGridFontSize(AppSettings.DefaultFontSize);

    private void Grid_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return;
        Zoom(e.Delta > 0 ? +1 : -1);
        e.Handled = true;
    }

    private void Zoom(int step)
    {
        var sizes = AppSettings.FontSizes;
        double current = Grid.FontSize;
        double next = step > 0
            ? sizes.FirstOrDefault(s => s > current + 0.01, sizes[^1])
            : sizes.LastOrDefault(s => s < current - 0.01, sizes[0]);
        SetGridFontSize(next);
    }

    /// <summary>Changes the grid's text size, scaling column widths to match, and remembers it.</summary>
    private void SetGridFontSize(double size)
    {
        CommitEdits();
        double ratio = size / Grid.FontSize;
        if (Math.Abs(ratio - 1) > 0.001)
        {
            SaveColumnWidths();
            foreach (var tab in _vm.Tabs)
                for (int i = 0; i < tab.ColumnWidths.Length; i++) tab.ColumnWidths[i] = Math.Round(tab.ColumnWidths[i] * ratio);
            foreach (var column in Grid.Columns.OfType<CsvTextColumn>())
                if (_vm.SelectedTab is { } t && column.ColumnIndex < t.ColumnWidths.Length)
                    column.Width = new DataGridLength(t.ColumnWidths[column.ColumnIndex]);
        }
        _settings.GridFontSize = size;
        _settings.Save();
        ApplyGridFont();
        _vm.StatusMessage = $"Zoom {size / AppSettings.DefaultFontSize:P0}";
    }

    /// <summary>Applies the font settings to the grid: family, size, and a row height to match.</summary>
    private void ApplyGridFont()
    {
        Grid.FontFamily = new FontFamily(_settings.GridFontFamily);
        Grid.FontSize = _settings.GridFontSize;
        UpdateRowHeaderWidth();
        ApplyGridStyles();   // the frozen title row and column use a size based on this one
    }

    /// <summary>Text size for frozen parts (the title row when it's the header, and a frozen first column): a bit larger.</summary>
    private double FrozenFontSize => Math.Round(Grid.FontSize * 1.15 * 2) / 2;

    private Style? _frozenCellStyle;

    private Style? _xamlColumnHeaderStyle;

    /// <summary>
    /// The grid's cell, row and header styles: the theme's, made compact like a spreadsheet (the Fluent theme
    /// gives each row 32 pixels), plus the header behaviour declared in MainWindow.xaml.
    /// </summary>
    private void ApplyGridStyles()
    {
        _xamlColumnHeaderStyle ??= Grid.ColumnHeaderStyle;
        var noMinHeight = new Setter(MinHeightProperty, 0.0);
        // With Freeze Top Row on, the headers are the frozen column titles: a bit larger, on a tinted background.
        var frozenShade = new Setter(BackgroundProperty, new DynamicResourceExtension(ThemeKeys.FrozenBackground));
        Grid.ColumnHeaderStyle = _vm.FreezeTopRow
            ? ThemeManager.Derive(typeof(DataGridColumnHeader), "DefaultDataGridColumnHeaderStyle",
                _xamlColumnHeaderStyle, noMinHeight, new Setter(FontSizeProperty, FrozenFontSize), frozenShade)
            : ThemeManager.Derive(typeof(DataGridColumnHeader), "DefaultDataGridColumnHeaderStyle",
                _xamlColumnHeaderStyle, noMinHeight);
        var center = new Setter(VerticalContentAlignmentProperty, VerticalAlignment.Center);
        Grid.CellStyle = ThemeManager.Derive(typeof(DataGridCell), "DefaultDataGridCellStyle", null, noMinHeight, center);
        _frozenCellStyle = ThemeManager.Derive(typeof(DataGridCell), "DefaultDataGridCellStyle", null, noMinHeight, center,
            new Setter(FontSizeProperty, FrozenFontSize), new Setter(FontWeightProperty, FontWeights.SemiBold),   // like the frozen titles
            new Setter(TemplateProperty, FindResource("FrozenCellTemplate")));
        // The row header keeps its own template from MainWindow.xaml (the theme's doesn't show row numbers).
        var rowStyle = ThemeManager.Derive(typeof(DataGridRow), "DefaultDataGridRowStyle", null, noMinHeight,
            new Setter(TemplateProperty, FindResource("RowTemplate")));   // one that draws the row's Background
        // Every other row faintly shaded. The theme's row style sets its own background, which would override
        // the grid's AlternatingRowBackground, so the stripe is a trigger here. (The inline title row's own
        // background is set directly on it, so it still wins.)
        var stripe = new Trigger { Property = ItemsControl.AlternationIndexProperty, Value = 1 };
        stripe.Setters.Add(new Setter(BackgroundProperty, new DynamicResourceExtension(ThemeKeys.AlternateRow)));
        rowStyle.Triggers.Add(stripe);
        Grid.RowStyle = rowStyle;
        ApplyFrozenColumns();
    }

    private void SaveWindowSettings()
    {
        _settings.FreezeTopRow = _vm.FreezeTopRow;
        _settings.FreezeFirstColumn = _vm.FreezeFirstColumn;
        _settings.ShowToolbar = _vm.ShowToolbar;
        _settings.Save();
    }
}
