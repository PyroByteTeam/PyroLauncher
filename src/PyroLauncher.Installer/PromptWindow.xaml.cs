using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace PyroLauncher.Installer;

/// <summary>The setup's own question box, styled like the rest of the window (instead of the system message box).</summary>
public partial class PromptWindow : Window
{
    private int _choice = -1;

    private PromptWindow(string title, string message, bool warning, string? cancel, string[] actions)
    {
        InitializeComponent();
        Title = title;
        TitleText.Text = title;
        MessageText.Text = message;
        Glyph.Text = warning ? "" : "";

        // Left to right: Cancel, the alternatives, then the main action highlighted.
        Button? cancelButton = null;
        if (cancel != null)
        {
            cancelButton = Add(cancel, -1, "Ghost");
            cancelButton.IsCancel = true;
        }
        Button? primary = null;
        for (var i = actions.Length - 1; i >= 0; i--)
            primary = Add(actions[i], i, i == 0 ? "Primary" : null);

        // A warning starts on Cancel, so an Enter pressed out of habit deletes nothing.
        var start = warning && cancelButton != null ? cancelButton : primary;
        Loaded += (_, _) => start?.Focus();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
    }

    private Button Add(string text, int choice, string? style)
    {
        var b = new Button { Content = text, Margin = new Thickness(10, 8, 0, 0), MinWidth = 96 };
        if (style != null) b.Style = (Style)FindResource(style);
        b.Click += (_, _) => { _choice = choice; Close(); };
        Buttons.Children.Add(b);
        return b;
    }

    private void Drag(object sender, MouseButtonEventArgs e) => DragMove();

    /// <summary>Shows the prompt over <paramref name="owner"/> and waits for an answer.</summary>
    /// <returns>The index of the chosen action, or -1 when cancelled (button, Esc or Alt+F4).</returns>
    public static int Show(Window owner, string title, string message, bool warning, string? cancel, params string[] actions)
    {
        var prompt = new PromptWindow(title, message, warning, cancel, actions) { Owner = owner };
        var content = (UIElement)owner.Content;
        content.Opacity = 0.4;
        try { prompt.ShowDialog(); }
        finally { content.Opacity = 1; }
        return prompt._choice;
    }
}
