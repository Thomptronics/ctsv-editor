using System.Windows;

namespace CtsvEditor.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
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
