using System.Windows;

namespace CtsvEditor.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var window = new MainWindow();
        MainWindow = window;
        window.Show();

        // CtsvEditor.exe "path\to\file.csv"
        if (e.Args.Length > 0) _ = window.OpenFileAsync(e.Args[0]);
    }
}
