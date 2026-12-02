using System.Windows;
using System.Windows.Media;
using CtsvEditor.Core;

namespace CtsvEditor.App;

/// <summary>Theme, grid font, fallback encoding and whether freeze choices are remembered.</summary>
public partial class SettingsWindow : Window
{
    private readonly List<string> _fonts;
    private readonly IReadOnlyList<int> _codePages = EncodingChoices.FallbackCodePages;

    public SettingsWindow(AppSettings current)
    {
        InitializeComponent();

        ThemeBox.ItemsSource = new[] { "Follow Windows (light or dark)", "Light", "Dark" };
        ThemeBox.SelectedIndex = (int)current.Theme;

        _fonts = Fonts.SystemFontFamilies.Select(f => f.Source).Distinct().Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        if (!_fonts.Contains(current.GridFontFamily, StringComparer.OrdinalIgnoreCase)) _fonts.Insert(0, current.GridFontFamily);
        FontBox.ItemsSource = _fonts;
        FontBox.SelectedIndex = _fonts.FindIndex(f => string.Equals(f, current.GridFontFamily, StringComparison.OrdinalIgnoreCase));

        var sizes = AppSettings.FontSizes.ToList();
        if (!sizes.Contains(current.GridFontSize)) sizes.Add(current.GridFontSize);
        sizes.Sort();
        SizeBox.ItemsSource = sizes.Select(s => s == AppSettings.DefaultFontSize ? $"{s} (default)" : s.ToString()).ToList();
        SizeBox.Tag = sizes;
        SizeBox.SelectedIndex = sizes.IndexOf(current.GridFontSize);

        EncodingBox.ItemsSource = _codePages.Select(cp => EncodingChoices.LongName(EncodingChoices.Fallback(cp))).ToList();
        int enc = _codePages.ToList().IndexOf(current.FallbackCodePage);
        EncodingBox.SelectedIndex = enc >= 0 ? enc : 0;

        RememberFreeze.IsChecked = current.RememberFreeze;
        RegisterTypes.IsChecked = FileAssociations.IsRegistered;
        Result = current;
    }

    /// <summary>The chosen settings (a copy; the caller applies them).</summary>
    public AppSettings Result { get; private set; }

    /// <summary>Whether CTSV Editor should be in Open with for .csv and .tsv (the registry is the record of this).</summary>
    public bool RegisterFileTypes { get; private set; }

    private void DefaultApps_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            FileAssociations.OpenDefaultAppsSettings();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            MessageBox.Show(this, $"Couldn't open Windows Settings.\n\n{ex.Message}", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        var sizes = (List<double>)SizeBox.Tag;
        Result = new AppSettings
        {
            Theme = (ThemeChoice)Math.Max(0, ThemeBox.SelectedIndex),
            GridFontFamily = FontBox.SelectedItem as string ?? "Segoe UI",
            GridFontSize = SizeBox.SelectedIndex >= 0 ? sizes[SizeBox.SelectedIndex] : AppSettings.DefaultFontSize,
            FallbackCodePage = _codePages[Math.Max(0, EncodingBox.SelectedIndex)],
            RememberFreeze = RememberFreeze.IsChecked == true,
        };
        RegisterFileTypes = RegisterTypes.IsChecked == true;
        DialogResult = true;
    }
}
