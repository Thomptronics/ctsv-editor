namespace CtsvEditor.Core;

/// <summary>The two file formats the editor supports (R1). The extension decides the format.</summary>
public enum FileFormat
{
    Csv,
    Tsv,
}

public static class FileFormats
{
    /// <summary>Filter string for Open/Save dialogs.</summary>
    public const string OpenDialogFilter = "CSV and TSV files (*.csv;*.tsv)|*.csv;*.tsv|CSV files (*.csv)|*.csv|TSV files (*.tsv)|*.tsv";

    /// <summary>Returns the format for a path, or null if its extension is not .csv or .tsv (any letter case).</summary>
    public static FileFormat? FromPath(string path)
    {
        var ext = Path.GetExtension(path);
        if (string.Equals(ext, ".csv", StringComparison.OrdinalIgnoreCase)) return FileFormat.Csv;
        if (string.Equals(ext, ".tsv", StringComparison.OrdinalIgnoreCase)) return FileFormat.Tsv;
        return null;
    }

    public static bool IsSupported(string path) => FromPath(path) is not null;

    public static char Delimiter(this FileFormat format) => format == FileFormat.Csv ? ',' : '\t';

    /// <summary>CSV fields may be quoted (RFC 4180). TSV fields are taken literally.</summary>
    public static bool UsesQuotes(this FileFormat format) => format == FileFormat.Csv;

    public static string DisplayName(this FileFormat format) => format == FileFormat.Csv ? "CSV" : "TSV";
}

public sealed class UnsupportedFileTypeException(string path)
    : Exception($"\"{Path.GetFileName(path)}\" is not a .csv or .tsv file. CTSV Editor only opens .csv and .tsv files.")
{
    public string FilePath { get; } = path;
}
