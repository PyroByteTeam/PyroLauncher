using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace PyroLauncher.Desktop.Controls;

/// <summary>
/// Popups are separate windows, outside the main window's compact-mode scale. This makes every one of them (context menus,
/// flyouts, tooltips) take the scale of the control it opens from.
/// </summary>
public static class PopupScale
{
    // The child is always set before a popup opens, and the scale is read while it opens.
    public static void Register() =>
        Popup.ChildProperty.Changed.AddClassHandler<Popup, Control?>((p, _) => p.SetCurrentValue(Popup.InheritsTransformProperty, true));
}
