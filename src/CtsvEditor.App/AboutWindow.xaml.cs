using System.Diagnostics;
using System.Windows;
using System.Windows.Navigation;

namespace CtsvEditor.App;

/// <summary>Help → About: name, version, copyright, license and where the source lives.</summary>
public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        VersionText.Text = $"Version {AppInfo.Version}";
        VersionText.ToolTip = AppInfo.BuildVersion;
        CopyrightText.Text = AppInfo.Copyright;
        RepoText.Text = AppInfo.RepositoryUrl.Replace("https://", "");
        RepoLink.NavigateUri = new Uri(AppInfo.RepositoryUrl);
        RuntimeText.Text = $"{AppInfo.Runtime}, {(Environment.Is64BitProcess ? "64-bit" : "32-bit")}";
    }

    private void Link_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            MessageBox.Show(this, $"Couldn't open the link.\n\n{ex.Message}", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        e.Handled = true;
    }
}
