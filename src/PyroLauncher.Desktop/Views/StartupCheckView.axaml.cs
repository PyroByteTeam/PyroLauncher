using Avalonia.Controls;
using Avalonia.Input;
using PyroLauncher.Core;
using PyroLauncher.UI.ViewModels;

namespace PyroLauncher.Desktop.Views;

public partial class StartupCheckView : UserControl
{
    private StartupCheckViewModel? _vm;

    public StartupCheckView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_vm != null) _vm.PropertyChanged -= OnVmChanged;
            _vm = DataContext as StartupCheckViewModel;
            if (_vm != null) _vm.PropertyChanged += OnVmChanged;
        };
    }

    /// <summary>A help page opens at its top; each section it reveals later ("didn't help", prompt copied) is scrolled into view.</summary>
    private void OnVmChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(StartupCheckViewModel.Help) || _vm?.Help is not { } help) return;
        Avalonia.Threading.Dispatcher.UIThread.Post(() => HelpScroll.Offset = default);
        help.PropertyChanged += (_, a) =>
        {
            if (a.PropertyName is nameof(ProblemHelpViewModel.ShowAi) or nameof(ProblemHelpViewModel.ShowReport))
                Avalonia.Threading.Dispatcher.UIThread.Post(HelpScroll.ScrollToEnd, Avalonia.Threading.DispatcherPriority.Background);
        };
    }

    /// <summary>Keeps the row being checked in view when the list is taller than the window.</summary>
    private void Row_DataContextChanged(object? sender, EventArgs e)
    {
        if (sender is not Control row || row.DataContext is not CheckItem item) return;
        item.PropertyChanged += (_, a) =>
        {
            if (a.PropertyName == nameof(CheckItem.State) && item.State == CheckState.Running) row.BringIntoView();
        };
    }

    private void Drag_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is Window w && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && e.ClickCount == 1) w.BeginMoveDrag(e);
    }
}
