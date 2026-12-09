using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using PyroLauncher.Instances;
using PyroLauncher.UI.ViewModels;

namespace PyroLauncher.Desktop.Views;

public partial class HomeView : UserControl
{
    private static readonly DataFormat<string> Format = DataFormat.CreateStringApplicationFormat("pyro.instance");
    private static readonly DataFormat<string> CategoryFormat = DataFormat.CreateStringApplicationFormat("pyro.category");
    private Point _down;
    private bool _pressed;
    private bool _dragging;
    private Instance? _dragged;

    // Drag ghost: a snapshot of the card that follows the pointer, while the card itself stays faded in place.
    private Control? _ghost;
    private Control? _source;
    private Point _grab;
    // Drop placeholder: a dashed card in the category under the pointer, at the spot the instance will land.
    private DropSlot? _slot;
    private CategoryGroup? _slotGroup;

    // Category reorder: the category dragged by its header handle.
    private Point _gripDown;
    private bool _gripPressed;
    private CategoryGroup? _draggedGroup;

    public HomeView()
    {
        InitializeComponent();
        // Drop is allowed on the whole page (AllowDrop is inherited), so drag-over events keep coming and the
        // ghost follows the pointer everywhere; only category boxes actually accept the drop.
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent, OnDragLeave);
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    private HomeViewModel Vm => (HomeViewModel)DataContext!;
    private HomeViewModel? _watched;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_watched != null) _watched.PropertyChanged -= OnVmPropertyChanged;
        _watched = DataContext as HomeViewModel;
        if (_watched != null) _watched.PropertyChanged += OnVmPropertyChanged;
    }

    private void OnVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(HomeViewModel.Detail)) return;
        foreach (var row in this.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("instRow"))) MarkSelected(row);
    }

    private void Row_AttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is Border row) MarkSelected(row);
    }

    /// <summary>Highlights the row of the instance shown beside the list.</summary>
    private void MarkSelected(Border row) =>
        row.Classes.Set("selected", row.DataContext is Instance inst && _watched?.Detail?.Instance == inst);

    private void Card_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.Source is Visual v && v.FindAncestorOfType<Button>(true) != null) return; // play button
        _down = e.GetPosition(this);
        _pressed = true;
        _dragging = false;
    }

    private async void Card_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_pressed || _dragging || sender is not Control { DataContext: Instance inst } card) return;
        var d = e.GetPosition(this) - _down;
        if (Math.Abs(d.X) < 6 && Math.Abs(d.Y) < 6) return;
        _dragging = true;
        _pressed = false;
        _dragged = inst;
        _slot = new DropSlot { Width = card.Bounds.Width, Height = card.Bounds.Height };
        ShowGhost(card, card, e);
        try
        {
            var data = new DataTransfer();
            data.Add(DataTransferItem.Create(Format, inst.Id));
            await DragDrop.DoDragDropAsync(e, data, DragDropEffects.Move);
        }
        finally
        {
            _dragged = null;
            HideGhost();
            HideSlot();
            _slot = null;
            ClearHighlights();
        }
    }

    /// <summary>Puts the placeholder in <paramref name="g"/>, or removes it when null (or the instance is already there).</summary>
    private void ShowSlot(CategoryGroup? g)
    {
        if (_dragged == null || _slot == null || g == null || g.Items.Contains(_dragged)) { HideSlot(); return; }
        if (_slotGroup != g) HideSlot();
        _slotGroup = g;
        g.ShowDropSlot(_slot, _dragged);
    }

    private void HideSlot()
    {
        _slotGroup?.HideDropSlot();
        _slotGroup = null;
    }

    private void Card_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_pressed && !_dragging && e.InitialPressMouseButton == MouseButton.Left && sender is Control { DataContext: Instance inst })
            Vm.OpenCommand.Execute(inst);
        _pressed = false;
    }

    private void Grip_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _gripDown = e.GetPosition(this);
        _gripPressed = true;
        e.Handled = true;
    }

    private void Grip_PointerReleased(object? sender, PointerReleasedEventArgs e) => _gripPressed = false;

    private async void Grip_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_gripPressed || _draggedGroup != null || sender is not Control { DataContext: CategoryGroup { IsUser: true } g } grip) return;
        var d = e.GetPosition(this) - _gripDown;
        if (Math.Abs(d.X) < 6 && Math.Abs(d.Y) < 6) return;
        _gripPressed = false;
        _draggedGroup = g;
        var header = grip.GetVisualAncestors().OfType<DockPanel>().FirstOrDefault(p => p.Classes.Contains("groupHeader"));
        if (header != null && GroupBorder(header) is { } box) ShowGhost(header, box, e);
        try
        {
            var data = new DataTransfer();
            data.Add(DataTransferItem.Create(CategoryFormat, g.Key!));
            await DragDrop.DoDragDropAsync(e, data, DragDropEffects.Move);
        }
        finally
        {
            _draggedGroup = null;
            HideGhost();
            ClearCategoryMarkers();
        }
    }

    /// <summary>Where the dragged category would land among the shown user categories, from the pointer's height.</summary>
    private int CategoryDropIndex(DragEventArgs e)
    {
        var y = e.GetPosition(this).Y;
        var boxes = this.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("group")).ToList();
        var index = 0;
        foreach (var g in Vm.Groups.Where(g => g.IsUser))
        {
            var box = boxes.FirstOrDefault(b => b.DataContext == g);
            if (box?.TranslatePoint(new Point(0, box.Bounds.Height / 2), this) is not { } mid || mid.Y > y) break;
            index++;
        }
        return index;
    }

    private void ShowCategoryMarker(int index)
    {
        var users = Vm.Groups.Where(g => g.IsUser).ToList();
        var from = _draggedGroup == null ? -1 : users.IndexOf(_draggedGroup);
        var noop = from < 0 || index == from || index == from + 1;
        for (var i = 0; i < users.Count; i++)
        {
            users[i].DropBefore = !noop && i == index;
            users[i].DropAfter = !noop && i == users.Count - 1 && index >= users.Count;
        }
    }

    private void ClearCategoryMarkers()
    {
        foreach (var g in Vm.Groups) g.DropBefore = g.DropAfter = false;
    }

    /// <summary>Shows a picture of <paramref name="snapshot"/> under the pointer and fades <paramref name="fade"/> in place.</summary>
    private void ShowGhost(Control snapshot, Control fade, PointerEventArgs e)
    {
        HideGhost();
        var size = snapshot.Bounds.Size;
        if (size.Width < 1 || size.Height < 1) return;
        try
        {
            var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
            var bmp = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(size.Width * scale), (int)Math.Ceiling(size.Height * scale)),
                new Vector(96 * scale, 96 * scale));
            bmp.Render(snapshot);
            _ghost = new Border
            {
                Width = size.Width,
                Height = size.Height,
                CornerRadius = new CornerRadius(12),
                ClipToBounds = true,
                Background = this.FindResource("Bg2") as IBrush,
                Opacity = 0.92,
                BoxShadow = BoxShadows.Parse("0 12 28 0 #66000000"),
                RenderTransform = new RotateTransform(-2),
                Child = new Image { Source = bmp, Stretch = Stretch.Fill },
            };
            _grab = e.GetPosition(snapshot);
            DragLayer.Children.Add(_ghost);
            MoveGhost(e.GetPosition(DragLayer));
            _source = fade;
            fade.Opacity = 0.35;
        }
        catch { _ghost = null; } // no ghost is better than no drag
    }

    private void MoveGhost(Point p)
    {
        if (_ghost == null) return;
        Canvas.SetLeft(_ghost, p.X - _grab.X);
        Canvas.SetTop(_ghost, p.Y - _grab.Y);
    }

    private void HideGhost()
    {
        if (_ghost != null)
        {
            DragLayer.Children.Remove(_ghost);
            if (_ghost is Border { Child: Image { Source: IDisposable bmp } }) bmp.Dispose();
            _ghost = null;
        }
        if (_source != null)
        {
            _source.Opacity = 1;
            _source = null;
        }
    }

    private static Border? GroupBorder(object? source) =>
        (source as Visual)?.GetSelfAndVisualAncestors().OfType<Border>().FirstOrDefault(b => b.Classes.Contains("group"));

    private void ClearHighlights()
    {
        foreach (var b in this.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("dropTarget")))
            b.Classes.Remove("dropTarget");
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        if (e.DataTransfer.Contains(CategoryFormat))
        {
            MoveGhost(e.GetPosition(DragLayer));
            e.DragEffects = DragDropEffects.Move;
            ShowCategoryMarker(CategoryDropIndex(e));
            return;
        }
        var ours = e.DataTransfer.Contains(Format);
        if (ours) MoveGhost(e.GetPosition(DragLayer));
        var target = ours ? GroupBorder(e.Source) : null;
        e.DragEffects = target != null ? DragDropEffects.Move : DragDropEffects.None;
        ClearHighlights();
        target?.Classes.Add("dropTarget");
        if (ours) ShowSlot(target?.DataContext as CategoryGroup);
    }

    private void OnDragLeave(object? sender, DragEventArgs e)
    {
        ClearHighlights();
        // Leave events also come when the pointer moves between elements of the page; only leaving the page clears the slot.
        if (!new Rect(Bounds.Size).Contains(e.GetPosition(this))) HideSlot();
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        if (_draggedGroup != null)
        {
            HideGhost();
            ClearCategoryMarkers();
            Vm.MoveCategory(_draggedGroup, CategoryDropIndex(e));
            return;
        }
        ClearHighlights();
        HideGhost();
        HideSlot();
        if (_dragged != null && GroupBorder(e.Source) is { DataContext: CategoryGroup g })
            Vm.MoveInstance(_dragged, g.Key);
    }
}
