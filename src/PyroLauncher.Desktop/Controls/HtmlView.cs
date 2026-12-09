using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using PyroLauncher.Core;
using TheArtOfDev.HtmlRenderer.Avalonia;

namespace PyroLauncher.Desktop.Controls;

/// <summary>Renders an HTML fragment (mod descriptions, changelogs) with dark styling. Links open in the browser.</summary>
public class HtmlView : UserControl
{
    public static readonly StyledProperty<string?> HtmlProperty = AvaloniaProperty.Register<HtmlView, string?>(nameof(Html));
    public string? Html { get => GetValue(HtmlProperty); set => SetValue(HtmlProperty, value); }

    /// <summary>
    /// Fit the height to the text instead of filling the space given (set once, in XAML). A short changelog then takes a
    /// few lines; one taller than MaxHeight scrolls inside.
    /// </summary>
    public static readonly StyledProperty<bool> FitHeightProperty = AvaloniaProperty.Register<HtmlView, bool>(nameof(FitHeight));
    public bool FitHeight { get => GetValue(FitHeightProperty); set => SetValue(FitHeightProperty, value); }

    /// <summary>Font sizes are in px placeholders ({body}, {h1}…), filled in from the theme's font size.</summary>
    private const string CssTemplate = """
        body { color:#d8d8d8; font-family:Inter, 'Segoe UI', sans-serif; font-size:{body}px; line-height:1.5; margin:0; padding:0 8px 20px 2px; background-color:transparent; }
        a { color:#ffffff; text-decoration:underline; }
        h1, h2, h3, h4 { color:#ffffff; font-weight:bold; margin:14px 0 6px 0; }
        h1 { font-size:{h1}px; } h2 { font-size:{h2}px; } h3 { font-size:{h3}px; }
        p { margin:0 0 10px 0; }
        p, li, ul, ol, div, span, em, strong, b, i, td, th, dd, dt, small, center, font { color:#d8d8d8; }
        img { max-width:100%; }
        code { background-color:#222222; font-family:Consolas, Menlo, monospace; font-size:{code}px; }
        pre { background-color:#1e1e1e; padding:8px; }
        blockquote { border-left:3px solid #444444; margin:0; padding:2px 12px; color:#aaaaaa; }
        table { border-collapse:collapse; } td, th { border:1px solid #333333; padding:4px 8px; }
        hr { border:0; border-top:1px solid #333333; }
        .empty { color:#777777; font-style:italic; }
        """;

    private HtmlControl _panel;

    public HtmlView()
    {
        _panel = CreatePanel(false);
        Content = _panel;
        AttachedToVisualTree += (_, _) =>
        {
            FontScale.Instance.PropertyChanged += OnFontScaleChanged;
            var css = BuildCss();
            if (_panel.BaseStylesheet != css) _panel.BaseStylesheet = css;
        };
        DetachedFromVisualTree += (_, _) => FontScale.Instance.PropertyChanged -= OnFontScaleChanged;
    }

    private HtmlControl CreatePanel(bool fit)
    {
        HtmlControl panel = fit
            ? new HtmlLabel { Background = Brushes.Transparent, BaseStylesheet = BuildCss(), AutoSizeHeightOnly = true }
            : new HtmlPanel { Background = Brushes.Transparent, BaseStylesheet = BuildCss() };
        panel.LinkClicked += (_, e) =>
        {
            e.Event.Handled = true;
            var link = e.Event.Link;
            if (link.StartsWith("http", StringComparison.OrdinalIgnoreCase)) Ui.OpenUrl(link);
        };
        return panel;
    }

    /// <summary>
    /// A scroller that keeps the wheel to itself while its text is taller than it: reaching the end does not pass the
    /// scroll on to the page around it. Text that fits leaves the wheel to the page.
    /// </summary>
    private static ScrollViewer CreateScroller(Control content)
    {
        var sv = new ScrollViewer { Content = content, IsScrollChainingEnabled = false };
        sv.AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            if (sv.Extent.Height > sv.Viewport.Height + 0.5) e.Handled = true;
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        return sv;
    }

    /// <summary>Sizes match the launcher's own text (14 px body) and follow the theme's font size.</summary>
    private static string BuildCss()
    {
        var f = FontScale.Instance.Value;
        string Px(double size) => Math.Round(size * f, 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return CssTemplate.Replace("{body}", Px(13.5)).Replace("{h1}", Px(21)).Replace("{h2}", Px(18)).Replace("{h3}", Px(15.5)).Replace("{code}", Px(12));
    }

    private void OnFontScaleChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FontScale.Value)) _panel.BaseStylesheet = BuildCss();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == FitHeightProperty)
        {
            _panel = CreatePanel(FitHeight);
            _panel.Text = string.IsNullOrWhiteSpace(Html) ? "<p class='empty'>Nothing here.</p>" : Html;
            // HtmlLabel does not scroll by itself.
            Content = FitHeight ? CreateScroller(_panel) : _panel;
        }
        if (change.Property == HtmlProperty)
            _panel.Text = string.IsNullOrWhiteSpace(Html) ? "<p class='empty'>Nothing here.</p>" : Html;
    }
}
