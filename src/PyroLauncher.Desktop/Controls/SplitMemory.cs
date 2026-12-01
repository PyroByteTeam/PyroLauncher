using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using PyroLauncher.Core;

namespace PyroLauncher.Desktop.Controls;

/// <summary>
/// Remembers where a <see cref="GridSplitter"/> between rows 0 and 2 of a grid was dragged to (e.g. version list vs changelog),
/// so every page with the same key opens with the same split. Stored in launcher settings as the share of row 0.
/// </summary>
public static class SplitMemory
{
    public static readonly AttachedProperty<string?> KeyProperty =
        AvaloniaProperty.RegisterAttached<Grid, string?>("Key", typeof(SplitMemory));

    public static string? GetKey(Grid g) => g.GetValue(KeyProperty);
    public static void SetKey(Grid g, string? value) => g.SetValue(KeyProperty, value);

    static SplitMemory()
    {
        KeyProperty.Changed.AddClassHandler<Grid>((g, e) =>
        {
            if (e.OldValue == null && e.NewValue != null)
            {
                g.AddHandler(Thumb.DragCompletedEvent, (_, _) => Save(g), RoutingStrategies.Bubble, handledEventsToo: true);
                // XAML sets the key before the row definitions exist, so the saved split is applied once the grid is shown.
                g.AttachedToVisualTree += (_, _) => Apply(g);
                g.PropertyChanged += (_, pe) => { if (pe.Property == Visual.IsVisibleProperty && g.IsVisible) Apply(g); };
            }
            Apply(g);
        });
    }

    private static void Apply(Grid g)
    {
        if (GetKey(g) is not { } key || g.RowDefinitions.Count < 3) return;
        if (!SettingsService.Current.SplitRatios.TryGetValue(key, out var r) || double.IsNaN(r)) return;
        r = Math.Clamp(r, 0.05, 0.95);
        g.RowDefinitions[0].Height = new GridLength(r, GridUnitType.Star);
        g.RowDefinitions[2].Height = new GridLength(1 - r, GridUnitType.Star);
    }

    private static void Save(Grid g)
    {
        if (GetKey(g) is not { } key || g.RowDefinitions.Count < 3) return;
        double a = g.RowDefinitions[0].ActualHeight, b = g.RowDefinitions[2].ActualHeight;
        if (a + b <= 0) return;
        SettingsService.Current.SplitRatios[key] = Math.Round(a / (a + b), 4);
        SettingsService.Save();
    }
}
