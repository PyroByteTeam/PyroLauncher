using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using PyroLauncher.Servers;
using PyroLauncher.UI.ViewModels;

namespace PyroLauncher.Desktop.Views;

public partial class ServerPacksView : UserControl
{
    public ServerPacksView() => InitializeComponent();

    private ServerPacksViewModel? _watched;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_watched != null) _watched.PropertyChanged -= OnVmPropertyChanged;
        _watched = DataContext as ServerPacksViewModel;
        if (_watched != null) _watched.PropertyChanged += OnVmPropertyChanged;
    }

    private void OnVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ServerPacksViewModel.Detail)) return;
        foreach (var row in this.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("instRow"))) MarkSelected(row);
    }

    private void Row_AttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is Border row) MarkSelected(row);
    }

    /// <summary>Highlights the row of the pack shown beside the list.</summary>
    private void MarkSelected(Border row) =>
        row.Classes.Set("selected", row.DataContext is ServerPack pack && _watched?.Detail?.Pack == pack);
}
