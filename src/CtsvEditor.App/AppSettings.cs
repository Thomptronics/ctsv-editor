using System.Text.Json;

namespace CtsvEditor.App;

public enum ThemeChoice { System, Light, Dark }

/// <summary>Preferences kept between sessions, stored as JSON in %AppData%\CTSV Editor\settings.json.</summary>
public sealed class AppSettings
{
    public const int MaxRecentFiles = 10;
    public const double DefaultFontSize = 12;
    public static readonly double[] FontSizes = [8, 9, 10, 11, 12, 13, 14, 16, 18, 20, 24, 28, 32, 40];

    public List<string> RecentFiles { get; set; } = [];

    /// <summary>Code page assumed for files with no byte-order mark that aren't valid UTF-8.</summary>
    public int FallbackCodePage { get; set; } = 1252;

    public string GridFontFamily { get; set; } = "Segoe UI";

    public double GridFontSize { get; set; } = DefaultFontSize;

    public ThemeChoice Theme { get; set; } = ThemeChoice.System;

    /// <summary>When on, the freeze choices below are restored at startup.</summary>
    public bool RememberFreeze { get; set; } = true;

    public bool FreezeTopRow { get; set; } = true;

    public bool FreezeFirstColumn { get; set; }

    /// <summary>Whether the toolbar is shown; always remembered.</summary>
    public bool ShowToolbar { get; set; } = true;

    private static readonly JsonSerializerOptions s_json = new() { WriteIndented = true };

    public static string FilePath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CTSV Editor", "settings.json");

    /// <summary>Loads the settings, or defaults if there are none yet (or the file can't be read).</summary>
    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath) && JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), s_json) is { } s)
                return s.Normalized();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            // Bad or unreadable settings: start from defaults rather than fail to start.
        }
        return new AppSettings();
    }

    /// <summary>Saves the settings. Failure is ignored: preferences aren't worth an error message.</summary>
    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            string temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, s_json));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
        }
    }

    /// <summary>Puts a file at the top of the recent list.</summary>
    public void AddRecent(string path)
    {
        RecentFiles.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        RecentFiles.Insert(0, path);
        if (RecentFiles.Count > MaxRecentFiles) RecentFiles.RemoveRange(MaxRecentFiles, RecentFiles.Count - MaxRecentFiles);
    }

    public void RemoveRecent(string path) =>
        RecentFiles.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));

    private AppSettings Normalized()
    {
        RecentFiles = (RecentFiles ?? []).Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxRecentFiles).ToList();
        if (double.IsNaN(GridFontSize) || GridFontSize < FontSizes[0] || GridFontSize > FontSizes[^1]) GridFontSize = DefaultFontSize;
        if (string.IsNullOrWhiteSpace(GridFontFamily)) GridFontFamily = "Segoe UI";
        if (!Enum.IsDefined(Theme)) Theme = ThemeChoice.System;
        return this;
    }
}
