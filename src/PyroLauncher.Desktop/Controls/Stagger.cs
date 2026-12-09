using Avalonia;
using Avalonia.Controls;

namespace PyroLauncher.Desktop.Controls;

/// <summary>
/// Items of an ItemsControl fade in one after another: <c>c:Stagger.Enabled="True"</c>. Each new container gets the class
/// <c>st0</c>…<c>st8</c> the same entry animation as <c>.enter</c> started 28 ms later per item and capped
/// at the ninth (played by <see cref="Entrance"/>), so a long list is fully shown in about 0.55 s. Meant for non-virtualized lists: recycled containers would
/// replay the animation while scrolling.
/// </summary>
public class Stagger : AvaloniaObject
{
    public static readonly AttachedProperty<bool> EnabledProperty = AvaloniaProperty.RegisterAttached<Stagger, ItemsControl, bool>("Enabled");

    public static bool GetEnabled(ItemsControl c) => c.GetValue(EnabledProperty);
    public static void SetEnabled(ItemsControl c, bool v) => c.SetValue(EnabledProperty, v);

    public const int Steps = 8;

    static Stagger()
    {
        EnabledProperty.Changed.AddClassHandler<ItemsControl>((c, e) =>
        {
            c.ContainerPrepared -= OnPrepared;
            if (e.NewValue is true) c.ContainerPrepared += OnPrepared;
        });
    }

    private static void OnPrepared(object? sender, ContainerPreparedEventArgs e)
    {
        for (var i = 0; i <= Steps; i++) e.Container.Classes.Remove("st" + i);
        e.Container.Classes.Add("st" + Math.Min(e.Index, Steps));
    }
}
