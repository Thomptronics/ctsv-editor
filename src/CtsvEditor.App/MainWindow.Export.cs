using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using CtsvEditor.Core;
using CtsvEditor.Core.Exporting;
using Microsoft.Win32;

namespace CtsvEditor.App;

/// <summary>Export to HTML and the Settings dialog.</summary>
public partial class MainWindow
{
    /// <summary>Above this many cells, warn that the page may be slow in a browser.</summary>
    private const long LargeExportCells = 5_000_000;

    private void ExportHtml_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (Doc is not { } doc || _rows is null) return;
        CommitEdits();

        bool onlyShown = false;
        if (_rows.IsFiltered)
        {
            var answer = MessageBox.Show(this,
                "Filters are hiding some rows.\n\n" +
                $"Yes: export only the {_rows.DataCount:N0} rows shown\n" +
                $"No: export all {doc.Rows.Count:N0} rows",
                "Export to HTML", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Cancel) return;
            onlyShown = answer == MessageBoxResult.Yes;
        }

        int rowCount = onlyShown ? _rows.DataCount : doc.Rows.Count;
        long cells = (long)rowCount * doc.ColumnCount;
        if (cells > LargeExportCells && MessageBox.Show(this,
                $"That's {cells:N0} cells. The page will be large and may be slow to open in a browser.\n\nExport anyway?",
                "Export to HTML", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
            return;

        var dialog = new SaveFileDialog
        {
            Title = "Export to HTML",
            Filter = "Web page (*.html)|*.html",
            FileName = Path.GetFileNameWithoutExtension(doc.FilePath) + ".html",
            InitialDirectory = CurrentFolder(),
            DefaultExt = ".html",
            AddExtension = true,
            OverwritePrompt = true,
        };
        if (dialog.ShowDialog(this) != true) return;
        string path = dialog.FileName;

        IEnumerable<ExportRow> rows = onlyShown
            ? Enumerable.Range(0, _rows.Count)
                .Select(_rows.DocIndexOfView)
                .OfType<int>()
                .Select(d => new ExportRow(d + 1, doc.Rows[d]))
            : doc.Rows.Select((r, i) => new ExportRow(i + 1, r));

        try
        {
            using (new WaitCursor()) HtmlExporter.Save(path, doc, rows, DateTime.Now, freezeFirstColumn: _vm.FreezeFirstColumn);
        }
        catch (Exception ex) when (IsFileError(ex) || ex is OutOfMemoryException)
        {
            MessageBox.Show(this, $"Couldn't export to \"{Path.GetFileName(path)}\".\n\n{ex.Message}", "Export failed",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        _vm.StatusMessage = $"Exported {rowCount:N0} rows to {Path.GetFileName(path)}";
        string tipNote = HtmlExporter.PlanColumns(doc).TooltipFrom.Count > 0
            ? $"The \"{HtmlExporter.SecurityAnswersTitle}\" column is left out; its answers show as tooltips on the \"{HtmlExporter.PasswordTitle}\" cells.\n\n"
            : "";
        if (MessageBox.Show(this,
                $"Exported {rowCount:N0} rows to \"{Path.GetFileName(path)}\".\n\n{tipNote}Open it in your web browser now?",
                "Export to HTML", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
        {
            try
            {
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                MessageBox.Show(this, $"Couldn't open the page.\n\n{ex.Message}", "Export to HTML",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }

    private void Settings_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        CommitEdits();
        var dialog = new SettingsWindow(_settings) { Owner = this };
        if (dialog.ShowDialog() != true) return;

        var chosen = dialog.Result;
        if (chosen.Theme != _settings.Theme)
        {
            _settings.Theme = chosen.Theme;
            ThemeManager.Apply(chosen.Theme);
        }
        _settings.FallbackCodePage = chosen.FallbackCodePage;
        _settings.RememberFreeze = chosen.RememberFreeze;
        bool familyChanged = chosen.GridFontFamily != _settings.GridFontFamily;
        _settings.GridFontFamily = chosen.GridFontFamily;
        if (Math.Abs(chosen.GridFontSize - Grid.FontSize) > 0.01) SetGridFontSize(chosen.GridFontSize);   // also saves
        else if (familyChanged) ApplyGridFont();
        _settings.Save();
        _vm.StatusMessage = "Settings saved.";

        if (dialog.RegisterFileTypes != FileAssociations.IsRegistered) SetFileAssociations(dialog.RegisterFileTypes);
    }

    private void SetFileAssociations(bool register)
    {
        try
        {
            if (register) FileAssociations.Register();
            else FileAssociations.Unregister();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            MessageBox.Show(this, $"Couldn't change the file types.\n\n{ex.Message}", "Settings",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!register)
        {
            _vm.StatusMessage = "CTSV Editor removed from \"Open with\" for .csv and .tsv files.";
            return;
        }
        _vm.StatusMessage = "CTSV Editor added to \"Open with\" for .csv and .tsv files.";
        if (MessageBox.Show(this,
                "CTSV Editor is now in the \"Open with\" list for .csv and .tsv files.\n\n" +
                "To open these files with it when you double-click them, Windows needs you to choose it as the default app. " +
                "Open Windows Settings to do that now?",
                "File types", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            try
            {
                FileAssociations.OpenDefaultAppsSettings();
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                MessageBox.Show(this, $"Couldn't open Windows Settings.\n\n{ex.Message}", "File types",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
