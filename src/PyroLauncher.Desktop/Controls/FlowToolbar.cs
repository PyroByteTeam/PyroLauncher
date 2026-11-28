using Avalonia;
using Avalonia.Controls;

namespace PyroLauncher.Desktop.Controls;

/// <summary>
/// A toolbar of two parts: a stretching one (search box, drop-down) and the actions after it. They share a line while the
/// stretching part keeps at least <see cref="MinFill"/>; otherwise the actions move to a second line, where a WrapPanel
/// can break them further.
/// </summary>
public class FlowToolbar : Panel
{
    public static readonly StyledProperty<double> MinFillProperty = AvaloniaProperty.Register<FlowToolbar, double>(nameof(MinFill), 180);
    public static readonly StyledProperty<double> SpacingProperty = AvaloniaProperty.Register<FlowToolbar, double>(nameof(Spacing), 8);

    public double MinFill { get => GetValue(MinFillProperty); set => SetValue(MinFillProperty, value); }
    public double Spacing { get => GetValue(SpacingProperty); set => SetValue(SpacingProperty, value); }

    private bool _stacked;

    static FlowToolbar() => AffectsMeasure<FlowToolbar>(MinFillProperty, SpacingProperty);

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count != 2) return base.MeasureOverride(availableSize);
        var (fill, actions) = (Children[0], Children[1]);
        var width = availableSize.Width;
        actions.Measure(Size.Infinity);
        _stacked = actions.DesiredSize.Width + Spacing + MinFill > width;
        if (_stacked)
        {
            actions.Measure(new Size(width, double.PositiveInfinity));
            fill.Measure(new Size(width, double.PositiveInfinity));
            return new Size(Math.Max(fill.DesiredSize.Width, actions.DesiredSize.Width), fill.DesiredSize.Height + Spacing + actions.DesiredSize.Height);
        }
        fill.Measure(new Size(Math.Max(0, width - actions.DesiredSize.Width - Spacing), double.PositiveInfinity));
        return new Size(fill.DesiredSize.Width + Spacing + actions.DesiredSize.Width, Math.Max(fill.DesiredSize.Height, actions.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count != 2) return base.ArrangeOverride(finalSize);
        var (fill, actions) = (Children[0], Children[1]);
        if (_stacked)
        {
            fill.Arrange(new Rect(0, 0, finalSize.Width, fill.DesiredSize.Height));
            actions.Arrange(new Rect(0, fill.DesiredSize.Height + Spacing, finalSize.Width, actions.DesiredSize.Height));
        }
        else
        {
            var w = actions.DesiredSize.Width;
            fill.Arrange(new Rect(0, 0, Math.Max(0, finalSize.Width - w - Spacing), finalSize.Height));
            actions.Arrange(new Rect(finalSize.Width - w, 0, w, finalSize.Height));
        }
        return finalSize;
    }
}
