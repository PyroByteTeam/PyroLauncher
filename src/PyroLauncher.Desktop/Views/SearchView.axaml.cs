using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PyroLauncher.UI.ViewModels;

namespace PyroLauncher.Desktop.Views;

/// <summary>Global search panel. Keys are read before the text box sees them, so the arrows move through the results.</summary>
public partial class SearchView : UserControl
{
    private SearchViewModel? _vm;

    public SearchView()
    {
        InitializeComponent();
        Input.AddHandler(KeyDownEvent, Input_KeyDown, RoutingStrategies.Tunnel);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm != null) _vm.PropertyChanged -= Vm_PropertyChanged;
        _vm = DataContext as SearchViewModel;
        if (_vm != null) _vm.PropertyChanged += Vm_PropertyChanged;
        // The view is only created the first time the search is shown, after IsOpen already changed.
        if (_vm?.IsOpen == true) FocusInput();
    }

    private void FocusInput() => Dispatcher.UIThread.Post(() => Input.Focus(), DispatcherPriority.Loaded);

    private void Vm_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SearchViewModel.IsOpen) && _vm?.IsOpen == true)
            FocusInput();
        else if (e.PropertyName == nameof(SearchViewModel.SelectedIndex) && _vm?.SelectedIndex >= 0)
            List.ScrollIntoView(_vm.SelectedIndex);
    }

    private void Input_KeyDown(object? sender, KeyEventArgs e)
    {
        if (_vm == null) return;
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        switch (e.Key)
        {
            case Key.Escape:
                _vm.Close();
                break;
            case Key.Down:
                _vm.Move(1);
                break;
            case Key.Up:
                _vm.Move(-1);
                break;
            case Key.PageDown:
                _vm.Move(6);
                break;
            case Key.PageUp:
                _vm.Move(-6);
                break;
            case Key.Enter:
                _vm.RunSelected();
                break;
            case Key.Tab:
                if (shift || !_vm.Complete()) _vm.CycleScope(shift ? -1 : 1);
                MoveCaretToEnd();
                break;
            case Key.Right when Input.CaretIndex == (Input.Text?.Length ?? 0) && e.KeyModifiers == KeyModifiers.None:
                if (!_vm.Complete()) return;
                MoveCaretToEnd();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void MoveCaretToEnd() => Dispatcher.UIThread.Post(() => Input.CaretIndex = Input.Text?.Length ?? 0);

    private void List_Tapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is Control c && c.FindAncestorOfType<ListBoxItem>(true) is { DataContext: SearchEntry entry })
            _vm?.Run(entry);
    }

    private void Backdrop_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source == Backdrop) _vm?.Close();
    }
}
