using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using PyroLauncher.Core;

namespace PyroLauncher.Desktop.Views;

public partial class ProjectDetailView : UserControl
{
    /// <summary>Whether the project facts (side, loaders, license, downloads) are folded away in compact mode.
    /// Shared by every detail pane for the session, so opening another project keeps the choice.</summary>
    private static bool _infoCollapsed = true;

    public ProjectDetailView()
    {
        InitializeComponent();
        AttachedToVisualTree += (_, _) =>
        {
            SettingsService.AppearanceChanged += OnAppearanceChanged;
            UpdateClasses();
        };
        DetachedFromVisualTree += (_, _) => SettingsService.AppearanceChanged -= OnAppearanceChanged;
    }

    private void OnAppearanceChanged() => Dispatcher.UIThread.Post(UpdateClasses);

    private void UpdateClasses()
    {
        Root.Classes.Set("compact", SettingsService.Current.CompactMode);
        Root.Classes.Set("infoCollapsed", _infoCollapsed);
        // The version list may shrink further in compact mode, so the changelog below keeps more of the height.
        var min = SettingsService.Current.CompactMode ? 64 : 120;
        VersionsGrid.RowDefinitions[0].MinHeight = min;
        VersionsGrid.RowDefinitions[2].MinHeight = min;
    }

    private void InfoToggle_Click(object? sender, RoutedEventArgs e)
    {
        _infoCollapsed = !_infoCollapsed;
        UpdateClasses();
    }
}
