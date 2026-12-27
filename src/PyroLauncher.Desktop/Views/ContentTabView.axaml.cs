using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using PyroLauncher.UI;
using PyroLauncher.UI.ViewModels;

namespace PyroLauncher.Desktop.Views;

public partial class ContentTabView : UserControl
{
    private ContentTabViewModel? _vm;

    public ContentTabView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach();
        AttachedToVisualTree += (_, _) => Attach();
        DetachedFromVisualTree += (_, _) => { if (_vm != null) _vm.PropertyChanged -= OnVmChanged; };

        AddHandler(DragDrop.DragEnterEvent, (_, e) => DropOverlay.IsVisible = e.DataTransfer.Contains(DataFormat.File), handledEventsToo: true);
        AddHandler(DragDrop.DragLeaveEvent, (_, e) =>
        {
            // Leaving a child raises DragLeave too; hide only when the pointer is outside the page.
            var p = e.GetPosition(this);
            if (p.X <= 0 || p.Y <= 0 || p.X >= Bounds.Width || p.Y >= Bounds.Height) DropOverlay.IsVisible = false;
        }, handledEventsToo: true);
        AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }, handledEventsToo: true);
        AddHandler(DragDrop.DropEvent, async (_, e) =>
        {
            DropOverlay.IsVisible = false;
            e.Handled = true;
            var files = e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).Where(p => p != null).Cast<string>().ToList();
            if (files is { Count: > 0 } && DataContext is ContentTabViewModel vm) await vm.AddFilesAsync(files);
        }, handledEventsToo: true);
    }

    private void Attach()
    {
        if (_vm != null) _vm.PropertyChanged -= OnVmChanged;
        _vm = DataContext as ContentTabViewModel;
        if (_vm != null) _vm.PropertyChanged += OnVmChanged;
        UpdateDetailWidth();
    }

    /// <summary>
    /// One context menu built on right-click instead of a menu per row, which would slow down showing hundreds of mods.
    /// </summary>
    private void Item_ContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Control row || row.DataContext is not PyroLauncher.Content.LocalItem item || _vm == null) return;
        e.Handled = true;
        MenuItem Item(string header, System.Windows.Input.ICommand cmd) => new() { Header = header, Command = cmd, CommandParameter = item };
        var menu = new ContextMenu
        {
            Items =
            {
                Item(L.T("Toggle on / off"), _vm.ToggleCommand),
                Item(L.T("Show in Explorer"), _vm.RevealCommand),
                new Separator(),
                Item(L.T("Delete"), _vm.DeleteCommand),
            },
        };
        menu.Closed += (_, _) => row.ContextMenu = null;
        row.ContextMenu = menu;
        menu.Open(row);
    }

    /// <summary>Below this page width an open detail pane leaves too little room for the list beside the filter panel.</summary>
    private const double CrowdedWidth = 1300;
    /// <summary>Below this page width the filter panel alone leaves too little room for the list.</summary>
    private const double NarrowWidth = 560;
    private bool _crowded, _filtersAutoHidden;

    /// <summary>The detail pane takes a bit more than half the width while a project is open (half in narrow windows).</summary>
    private void UpdateDetailWidth()
    {
        var detail = _vm?.HasDetail == true;
        var width = Root.Bounds.Width;
        Root.ColumnDefinitions[1].Width = detail
            ? new GridLength(width > 0 && width < 1100 ? 1 : 1.25, GridUnitType.Star)
            : new GridLength(0);
        UpdateFilterPanel(width > 0 && width < (detail ? CrowdedWidth : NarrowWidth));
    }

    /// <summary>
    /// Folds the filter panel away while the window is too narrow for everything side by side, and brings it back
    /// afterwards. Only reacts when crowding starts or ends, so the user can still open the panel by hand in between.
    /// </summary>
    private void UpdateFilterPanel(bool crowded)
    {
        if (crowded == _crowded) return;
        _crowded = crowded;
        if (crowded && FiltersToggle.IsChecked == true)
        {
            FiltersToggle.IsChecked = false;
            _filtersAutoHidden = true;
        }
        else if (!crowded && _filtersAutoHidden)
        {
            FiltersToggle.IsChecked = true;
            _filtersAutoHidden = false;
        }
    }

    private void Root_SizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged) UpdateDetailWidth();
    }

    /// <summary>A new search or a change of what is shown jumps back to the top, so matching installed items are visible first.</summary>
    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_vm == null) return;
        if (e.PropertyName == nameof(ContentTabViewModel.HasDetail)) UpdateDetailWidth();
        if (e.PropertyName is nameof(ContentTabViewModel.Query) or nameof(ContentTabViewModel.ShowInstalled) or nameof(ContentTabViewModel.ShowOnline))
            ListScroller.ScrollToHome();
    }
}
