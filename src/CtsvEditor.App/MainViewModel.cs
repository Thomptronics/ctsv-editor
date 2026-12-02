using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CtsvEditor.Core;

namespace CtsvEditor.App;

public partial class MainViewModel : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle), nameof(HasDocument), nameof(ShowPlaceholder), nameof(FormatText),
        nameof(EncodingText), nameof(LineEndingText), nameof(SizeText), nameof(UndoText), nameof(RedoText))]
    private CsvDocument? _document;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPlaceholder))]
    private bool _isLoading;

    [ObservableProperty]
    private string _loadingText = "";

    /// <summary>Short message on the right of the status bar (e.g. after a paste or save).</summary>
    [ObservableProperty]
    private string _statusMessage = "";

    /// <summary>Data rows shown when filters hide some, or null when every row is shown.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizeText))]
    private int? _visibleRowCount;

    /// <summary>Count, sum, average etc. of the selected cells; empty for fewer than two cells.</summary>
    [ObservableProperty]
    private string _statsText = "";

    /// <summary>R4: keep the column-title row in place while scrolling. On by default.</summary>
    [ObservableProperty]
    private bool _freezeTopRow = true;

    /// <summary>R4: keep the first column in place while scrolling sideways.</summary>
    [ObservableProperty]
    private bool _freezeFirstColumn;

    public bool HasDocument => Document is not null;

    public bool ShowPlaceholder => Document is null && !IsLoading;

    public string WindowTitle => Document is null
        ? "CTSV Editor"
        : $"{(Document.IsDirty ? "*" : "")}{Document.FileName} - CTSV Editor";

    public string FormatText => Document?.Format.DisplayName() ?? "";

    public string EncodingText => Document?.Encoding.DisplayName ?? "";

    public string LineEndingText => Document?.LineEnding.DisplayName() ?? "";

    public string SizeText => Document is null ? ""
        : VisibleRowCount is int shown
            ? $"Showing {shown:N0} of {Document.Rows.Count:N0} rows × {Document.ColumnCount:N0} columns (filtered)"
            : $"{Document.Rows.Count:N0} rows × {Document.ColumnCount:N0} columns";

    public string UndoText => Document?.History.UndoName is { } n ? $"_Undo {n}" : "_Undo";

    public string RedoText => Document?.History.RedoName is { } n ? $"_Redo {n}" : "_Redo";

    /// <summary>Call after any edit or save so the title, counts and Undo/Redo labels update.</summary>
    public void RefreshDocumentState()
    {
        OnPropertyChanged(nameof(WindowTitle));
        OnPropertyChanged(nameof(SizeText));
        OnPropertyChanged(nameof(EncodingText));
        OnPropertyChanged(nameof(UndoText));
        OnPropertyChanged(nameof(RedoText));
    }

    /// <summary>Loads a file on a background thread. Throws on errors; the window shows them.</summary>
    public async Task<CsvDocument> OpenAsync(string path, Encoding? encoding = null)
    {
        IsLoading = true;
        LoadingText = $"Loading {Path.GetFileName(path)}…";
        try
        {
            var doc = await Task.Run(() => DocumentLoader.Load(path, encoding));
            StatusMessage = "";
            Document = doc;
            return doc;
        }
        finally
        {
            IsLoading = false;
        }
    }
}
