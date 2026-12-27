using System.Windows;

namespace CtsvEditor.App;

public partial class App : Application
{
    /// <summary>Thickness of every scroll bar (App.xaml): twice the Fluent theme's 12.</summary>
    public const double ScrollBarThickness = 24;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // CtsvEditor.exe --export-html file.csv [out.html]: convert without opening a window (batch files, scripts).
        if (CommandLine.IsCommand(e.Args))
        {
            Shutdown(CommandLine.Run(e.Args));
            return;
        }
        ThemeManager.Apply(AppSettings.Load().Theme);
        FileAssociations.RefreshIfMoved();
        var window = new MainWindow();
        MainWindow = window;
        window.Show();

        // CtsvEditor.exe "path\to\file.csv" ["another.tsv" …]: each opens in its own tab.
        _ = OpenStartupFilesAsync(window, e.Args);
    }

    private static async Task OpenStartupFilesAsync(MainWindow window, string[] paths)
    {
        foreach (var path in paths) await window.OpenFileAsync(path);
    }
}
