using System.Windows;

namespace CtsvEditor.App;

/// <summary>Asks for one line of plain text (used to rename a column title).</summary>
public partial class TextPromptWindow : Window
{
    public TextPromptWindow(string title, string prompt, string initial)
    {
        InitializeComponent();
        Title = title;
        PromptText.Text = prompt;
        Input.Text = initial;
        Loaded += (_, _) =>
        {
            Input.Focus();
            Input.SelectAll();
        };
    }

    public string Value => Input.Text;

    private void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
