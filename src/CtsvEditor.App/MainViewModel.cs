using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CtsvEditor.Core;

namespace CtsvEditor.App;

public partial class MainViewModel : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle), nameof(HasDocument), nameof(FormatText),
        nameof(EncodingText), nameof(LineEndingText), nameof(SizeText))]
    private CsvDocument? _document;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPlaceholder))]
    private bool _isLoading;

    [ObservableProperty]
    private string _loadingText = "";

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

    public string SizeText => Document is null ? "" : $"{Document.Rows.Count:N0} rows × {Document.ColumnCount:N0} columns";

    /// <summary>Loads a file on a background thread. Throws on errors; the window shows them.</summary>
    public async Task<CsvDocument> OpenAsync(string path, Encoding? encoding = null)
    {
        IsLoading = true;
        LoadingText = $"Loading {Path.GetFileName(path)}…";
        try
        {
            var doc = await Task.Run(() => DocumentLoader.Load(path, encoding));
            Document = doc;
            return doc;
        }
        finally
        {
            IsLoading = false;
        }
    }
}
