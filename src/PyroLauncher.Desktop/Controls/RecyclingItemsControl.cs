using Avalonia.Controls;

namespace PyroLauncher.Desktop.Controls;

/// <summary>
/// An ItemsControl for long virtualized lists whose rows are reused while scrolling. The usual ContentPresenter container
/// loses its content when recycled, so every row scrolled into view was built again (styles, bindings, templates).
/// Here each container builds its row from <see cref="ItemsControl.ItemTemplate"/> once and afterwards only gets the
/// next item as its DataContext.
/// </summary>
public class RecyclingItemsControl : ItemsControl
{
    protected override Type StyleKeyOverride => typeof(ItemsControl);

    protected override bool NeedsContainerOverride(object? item, int index, out object? recycleKey)
    {
        recycleKey = DefaultRecycleKey;
        return true;
    }

    protected override Control CreateContainerForItemOverride(object? item, int index, object? recycleKey) => new RowHost();

    protected override void PrepareContainerForItemOverride(Control container, object? item, int index)
    {
        var host = (RowHost)container;
        host.DataContext = item;
        host.Child ??= ItemTemplate?.Build(item);
    }

    protected override void ClearContainerForItemOverride(Control container)
    {
    }

    private sealed class RowHost : Decorator;
}
