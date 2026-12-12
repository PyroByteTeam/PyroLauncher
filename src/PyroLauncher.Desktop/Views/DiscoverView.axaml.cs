using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using SettingsService = PyroLauncher.Core.SettingsService;
using PyroLauncher.UI.ViewModels;

namespace PyroLauncher.Desktop.Views;

public partial class DiscoverView : UserControl
{
    private DiscoverViewModel? _vm;
    private DispatcherTimer? _clearDrawer;
    private static readonly TransformOperations Open = TransformOperations.Parse("translateX(0px)");
    private TransformOperations _closed = TransformOperations.Parse("translateX(680px)");

    // The side panel's width is kept as a share of the page, so it follows window resizes.
    private const string WidthKey = "discover.drawer";
    private const double DefaultShare = 0.55, DrawerMinWidth = 420, MinLeftOver = 160;
    private double _share = SettingsService.Current.SplitRatios.TryGetValue(WidthKey, out var r) && r is > 0 and < 1 ? r : DefaultShare;
    private bool _dragging;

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
        Root.SizeChanged += (_, _) => FitDrawer();
        Grip.PointerPressed += OnGripPressed;
        Grip.PointerMoved += OnGripMoved;
        Grip.PointerReleased += OnGripReleased;
        Grip.PointerCaptureLost += (_, _) => EndDrag();
    }

    /// <summary>Sizes the side panel to its share of the page, kept between a readable minimum and a strip of page left visible.</summary>
    private void FitDrawer()
    {
        var page = Root.Bounds.Width;
        if (page <= 0) return;
        var max = Math.Max(DrawerMinWidth, page - MinLeftOver);
        var w = Math.Clamp(page * _share, Math.Min(DrawerMinWidth, page), Math.Min(max, page));
        Drawer.Width = w;
        _closed = TransformOperations.Parse($"translateX({Math.Ceiling(w) + 20}px)");
        if (_vm?.Drawer == null) Drawer.RenderTransform = _closed;
    }

    private void OnGripPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(Grip).Properties.IsLeftButtonPressed) return;
        _dragging = true;
        Grip.Classes.Add("dragging");
        e.Pointer.Capture(Grip);
        e.Handled = true;
    }

    private void OnGripMoved(object? sender, PointerEventArgs e)
    {
        if (!_dragging) return;
        var page = Root.Bounds.Width;
        if (page <= 0) return;
        _share = Math.Clamp((page - e.GetPosition(Root).X) / page, 0.05, 0.95);
        FitDrawer();
        // Keep the stored share matching what is shown, so a clamped drag doesn't jump on the next resize.
        _share = Drawer.Width / page;
        e.Handled = true;
    }

    private void OnGripReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_dragging) return;
        e.Pointer.Capture(null);
        EndDrag();
        e.Handled = true;
    }

    private void EndDrag()
    {
        if (!_dragging) return;
        _dragging = false;
        Grip.Classes.Remove("dragging");
        SettingsService.Current.SplitRatios[WidthKey] = Math.Round(_share, 4);
        SettingsService.Save();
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
            FitDrawer();
            Drawer.IsVisible = true;
            // One frame later, so the panel slides in from its closed position.
            Dispatcher.UIThread.Post(() => { if (_vm?.Drawer != null) Drawer.RenderTransform = Open; }, DispatcherPriority.Render);
            return;
        }
        Drawer.RenderTransform = _closed;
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
