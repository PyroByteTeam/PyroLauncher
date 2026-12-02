using System.Globalization;
using Avalonia;
using Avalonia.Controls;

namespace PyroLauncher.Desktop.Controls;

/// <summary>
/// Width breakpoints for a control: <c>c:Responsive.Below="1100:narrow,820:tiny"</c> adds the class <c>narrow</c> while the
/// control is narrower than 1100 and <c>tiny</c> while it is narrower than 820, so styles can rearrange the layout.
/// <c>c:Responsive.BelowHeight</c> does the same for the height. Sizes are in layout units, so they keep working under the
/// compact-mode scale.
/// </summary>
public static class Responsive
{
    public static readonly AttachedProperty<string?> BelowProperty =
        AvaloniaProperty.RegisterAttached<Control, string?>("Below", typeof(Responsive));

    public static readonly AttachedProperty<string?> BelowHeightProperty =
        AvaloniaProperty.RegisterAttached<Control, string?>("BelowHeight", typeof(Responsive));

    public static string? GetBelow(Control c) => c.GetValue(BelowProperty);
    public static void SetBelow(Control c, string? value) => c.SetValue(BelowProperty, value);
    public static string? GetBelowHeight(Control c) => c.GetValue(BelowHeightProperty);
    public static void SetBelowHeight(Control c, string? value) => c.SetValue(BelowHeightProperty, value);

    static Responsive()
    {
        BelowProperty.Changed.AddClassHandler<Control>((c, _) => Attach(c));
        BelowHeightProperty.Changed.AddClassHandler<Control>((c, _) => Attach(c));
    }

    private static void Attach(Control c)
    {
        c.SizeChanged -= OnSizeChanged;
        c.SizeChanged += OnSizeChanged;
        Update(c, GetBelow(c), c.Bounds.Width);
        Update(c, GetBelowHeight(c), c.Bounds.Height);
    }

    private static void OnSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (sender is not Control c) return;
        if (e.WidthChanged) Update(c, GetBelow(c), e.NewSize.Width);
        if (e.HeightChanged) Update(c, GetBelowHeight(c), e.NewSize.Height);
    }

    private static void Update(Control c, string? spec, double size)
    {
        if (string.IsNullOrWhiteSpace(spec)) return;
        foreach (var part in spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var i = part.IndexOf(':');
            if (i <= 0 || !double.TryParse(part[..i], NumberStyles.Float, CultureInfo.InvariantCulture, out var limit)) continue;
            // Size is 0 before the first layout pass: assume wide until measured.
            c.Classes.Set(part[(i + 1)..], size > 0 && size < limit);
        }
    }
}
