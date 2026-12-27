using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using PyroLauncher.UI.ViewModels;

namespace PyroLauncher.Desktop.Views;

public partial class ModpackPageView : UserControl
{
    /// <summary>Below this width the side panel leaves no room for the page, so it becomes a tab of its own.</summary>
    private const double NarrowWidth = 640;
    private const string DetailsTabKey = "details";
    private ModpackPageViewModel? _vm;

    public ModpackPageView()
    {
        InitializeComponent();
        // On Discover the page provides its own margins; inside an instance the instance page does.
        DataContextChanged += (_, _) =>
            Root.Margin = DataContext is ModpackPageViewModel { IsDiscoverMode: true } ? new Thickness(36, 0, 36, 0) : default;
        DataContextChanged += (_, _) => Attach(DataContext as ModpackPageViewModel);
        AttachedToVisualTree += (_, _) => Attach(DataContext as ModpackPageViewModel);
        DetachedFromVisualTree += (_, _) => Attach(null);
        Root.SizeChanged += (_, _) => ArrangeSide();
        TabBar.SizeChanged += (_, _) => ArrangeSide();
    }

    private void Attach(ModpackPageViewModel? vm)
    {
        if (_vm != null) _vm.PropertyChanged -= OnVmChanged;
        _vm = vm;
        if (_vm != null) _vm.PropertyChanged += OnVmChanged;
        ArrangeSide();
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ModpackPageViewModel.Tab)) ArrangeSide();
    }

    /// <summary>Puts the side panel beside the page, or under the tab bar as the Details tab when the page is narrow.</summary>
    private void ArrangeSide()
    {
        if (_vm == null || Root.Bounds.Width <= 0) return;
        var narrow = Root.Bounds.Width < NarrowWidth;
        if (!narrow && _vm.Tab == DetailsTabKey) _vm.Tab = "description";
        DetailsTab.IsVisible = narrow;
        Root.ColumnDefinitions[1].Width = new GridLength(narrow ? 0 : 320);
        Main.Margin = new Thickness(0, 0, narrow ? 0 : 20, 0);
        Grid.SetColumn(Side, narrow ? 0 : 1);
        Side.Margin = new Thickness(0, narrow ? TabBar.Bounds.Height + TabBar.Margin.Bottom : 0, 0, 0);
        Side.IsVisible = !narrow || _vm.Tab == DetailsTabKey;
    }
}
