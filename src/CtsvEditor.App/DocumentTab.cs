using CommunityToolkit.Mvvm.ComponentModel;
using CtsvEditor.Core;
using CtsvEditor.Core.Data;

namespace CtsvEditor.App;

/// <summary>Size and time of a file on disk, to notice when another program changes it.</summary>
public readonly record struct FileStamp(long Length, DateTime LastWriteUtc)
{
    public static readonly FileStamp Missing = new(-1, DateTime.MinValue);

    public static FileStamp Of(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists ? new FileStamp(info.Length, info.LastWriteTimeUtc) : Missing;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return Missing;
        }
    }
}

/// <summary>One open file: the document plus how it is being viewed (filters, column widths, scroll position).</summary>
public sealed partial class DocumentTab : ObservableObject, IDisposable
{
    private FileSystemWatcher? _watcher;

    public DocumentTab(CsvDocument document) => Document = document;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Header), nameof(ToolTip))]
    private CsvDocument _document;

    public string Header => (Document.IsDirty ? "*" : "") + Document.FileName;

    public string ToolTip => Document.IsNew ? "New document, not saved yet" : Document.FilePath;

    /// <summary>Call after edits and saves so the dirty mark and path update.</summary>
    public void RefreshHeader()
    {
        OnPropertyChanged(nameof(Header));
        OnPropertyChanged(nameof(ToolTip));
    }

    // ----- View state, kept while another tab is shown -----

    public Dictionary<int, ColumnFilter> Filters { get; } = [];

    public HashSet<CsvRow>? VisibleRows { get; set; }

    public double[] ColumnWidths { get; set; } = [];

    public CsvRow? CurrentRow { get; set; }

    public int CurrentColumn { get; set; }

    public double VerticalOffset { get; set; }

    public double HorizontalOffset { get; set; }

    // ----- Changes made outside the app -----

    /// <summary>What the file looked like when it was loaded or last saved here.</summary>
    public FileStamp Stamp { get; set; }

    /// <summary>Raised (on a background thread) when something touches the file on disk.</summary>
    public event EventHandler? FileTouched;

    /// <summary>Loads a different version of the file into this tab: filters and scroll position start fresh.</summary>
    public void Replace(CsvDocument document)
    {
        Filters.Clear();
        VisibleRows = null;
        ColumnWidths = [];
        CurrentRow = null;
        CurrentColumn = 0;
        VerticalOffset = HorizontalOffset = 0;
        Document = document;
    }

    /// <summary>Records the file's current size and time, and watches its folder for changes to it.</summary>
    public void TrackFile()
    {
        if (Document.IsNew) return;   // no file on disk yet
        Stamp = FileStamp.Of(Document.FilePath);
        string? dir = Path.GetDirectoryName(Document.FilePath);
        string name = Path.GetFileName(Document.FilePath);
        if (_watcher is { } w && string.Equals(w.Path, dir, StringComparison.OrdinalIgnoreCase)
            && string.Equals(w.Filter, name, StringComparison.OrdinalIgnoreCase))
            return;

        _watcher?.Dispose();
        _watcher = null;
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
        try
        {
            _watcher = new FileSystemWatcher(dir, name)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
            };
            FileSystemEventHandler touched = (_, _) => FileTouched?.Invoke(this, EventArgs.Empty);
            _watcher.Changed += touched;
            _watcher.Created += touched;
            _watcher.Deleted += touched;
            _watcher.Renamed += (_, _) => FileTouched?.Invoke(this, EventArgs.Empty);
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or PlatformNotSupportedException)
        {
            // Some network locations can't be watched; the stamp is still checked when the window is activated.
            _watcher?.Dispose();
            _watcher = null;
        }
    }

    public void Dispose()
    {
        _watcher?.Dispose();
        _watcher = null;
    }
}
