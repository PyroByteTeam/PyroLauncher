using Avalonia.Controls;
using Avalonia.Interactivity;
using PyroLauncher.UI;

namespace PyroLauncher.Desktop.Views;

/// <summary>A separate window with read-only text (such as a list of changes between versions). Several can be open at once.</summary>
public partial class TextWindow : Window
{
    public TextWindow() => InitializeComponent();

    public static void Open(string title, string text)
    {
        var w = new TextWindow { Title = title };
        w.Heading.Text = title;
        w.Body.Text = text;
        w.Show();
    }

    private async void Copy_Click(object? sender, RoutedEventArgs e)
    {
        var text = string.IsNullOrEmpty(Body.SelectedText) ? Body.Text : Body.SelectedText;
        if (Clipboard is { } c && text != null)
        {
            await c.SetTextAsync(text);
            Dialogs.Toast(L.T("Changes copied"));
        }
    }
}
