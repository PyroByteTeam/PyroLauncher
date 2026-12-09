using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace PyroLauncher.Desktop.Views.Demo;

/// <summary>Non-interactive demo of the launcher used by onboarding. <see cref="Page"/> picks what it shows, e.g.
/// "home", "instance-tabs", "instance-side", "content-grid", "discover-grid", "discover-list", "servers-cards",
/// "servers-list", "profile", "presets", "downloads", "settings". A "compact:" prefix shows the page in compact mode.</summary>
public partial class DemoWindow : UserControl
{
    public static readonly StyledProperty<string?> PageProperty = AvaloniaProperty.Register<DemoWindow, string?>(nameof(Page));

    public string? Page
    {
        get => GetValue(PageProperty);
        set => SetValue(PageProperty, value);
    }

    public DemoWindow() => InitializeComponent();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PageProperty) Show(Page ?? "home");
    }

    /// <summary>Content scale of the "compact:" pages, matching the main window in compact mode.</summary>
    private const double CompactScale = 0.85;

    private void Show(string page)
    {
        // "compact:home" draws the page as compact mode does: smaller, so more fits in the same window.
        const string compactPrefix = "compact:";
        var compact = page.StartsWith(compactPrefix, StringComparison.Ordinal);
        if (compact) page = page[compactPrefix.Length..];
        Scaler.LayoutTransform = compact ? new ScaleTransform(CompactScale, CompactScale) : null;

        var dash = page.IndexOf('-');
        var (area, variant) = dash < 0 ? (page, "") : (page[..dash], page[(dash + 1)..]);
        Host.Content = area switch
        {
            "instance" => new DemoInstance { Variant = variant },
            "content" => new DemoInstance { ModsAsGrid = variant == "grid" }, // keeps the menu style just picked
            "discover" => new DemoDiscover { Variant = variant },
            "servers" => new DemoServers { Variant = variant },
            "profile" => new DemoProfile(),
            "presets" => new DemoPresets(),
            "downloads" => new DemoDownloads(),
            "lan" => new DemoLan(),
            "settings" => new DemoSettings(),
            _ => new DemoHome(),
        };
        // The profile page has no sidebar entry; it opens from the account head at the bottom, so that is outlined instead.
        RadioButton? nav = area switch
        {
            "servers" => NavServers,
            "discover" => NavDiscover,
            "profile" => null,
            "presets" => NavPresets,
            "downloads" => NavDownloads,
            "lan" => NavLan,
            "settings" => NavSettings,
            _ => NavHome,
        };
        foreach (var r in new[] { NavHome, NavServers, NavDiscover, NavPresets, NavDownloads, NavLan, NavSettings })
            r.IsChecked = r == nav;
        AccountHead.BorderThickness = new Thickness(nav == null ? 2 : 0);
    }
}
