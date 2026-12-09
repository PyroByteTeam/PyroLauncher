using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using PyroLauncher.UI.ViewModels;

namespace PyroLauncher.Desktop.Views;

public partial class DiscoverView : UserControl
{
    private DiscoverViewModel? _vm;
    private DispatcherTimer? _clearDrawer;
    private static readonly TransformOperations Open = TransformOperations.Parse("translateX(0px)");
    private static readonly TransformOperations Closed = TransformOperations.Parse("translateX(680px)");

    public DiscoverView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach();
        AttachedToVisualTree += (_, _) => Attach();
        DetachedFromVisualTree += (_, _) => Detach();
        // Infinite scroll: load the next page when close to the bottom.
        Scroller.ScrollChanged += (_, _) =>
        {
            if (_vm == null || Scroller.Extent.Height <= Scroller.Viewport.Height) return;
            if (Scroller.Offset.Y + Scroller.Viewport.Height > Scroller.Extent.Height - 400) _vm.LoadMoreCommand.Execute(null);
        };
    }

    private void Attach()
    {
        Detach();
        _vm = DataContext as DiscoverViewModel;
        if (_vm == null) return;
        _vm.ResultsReset += ScrollTop;
        _vm.PropertyChanged += OnVmPropertyChanged;
        ShowDrawer();
    }

    private void Detach()
    {
        if (_vm == null) return;
        _vm.ResultsReset -= ScrollTop;
        _vm.PropertyChanged -= OnVmPropertyChanged;
        _vm = null;
    }

    private void OnVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DiscoverViewModel.Drawer)) ShowDrawer();
    }

    /// <summary>Puts the open modpack in the side panel. On close the old one stays until the panel has slid away.</summary>
    private void ShowDrawer()
    {
        _clearDrawer?.Stop();
        if (_vm?.Drawer is { } d)
        {
            DrawerHost.Content = d;
            Drawer.IsVisible = true;
            // One frame later, so the panel slides in from its closed position.
            Dispatcher.UIThread.Post(() => { if (_vm?.Drawer != null) Drawer.RenderTransform = Open; }, DispatcherPriority.Render);
            return;
        }
        Drawer.RenderTransform = Closed;
        _clearDrawer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(320), DispatcherPriority.Background, (_, _) =>
        {
            _clearDrawer!.Stop();
            if (_vm?.Drawer != null) return;
            DrawerHost.Content = null;
            Drawer.IsVisible = false;
        });
        _clearDrawer.Start();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _vm?.Drawer != null)
        {
            _vm.Drawer = null;
            e.Handled = true;
            return;
        }
        base.OnKeyDown(e);
    }

    private void ScrollTop() => Scroller.ScrollToHome();
}
