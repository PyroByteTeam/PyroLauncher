using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace PyroLauncher.Desktop.Controls;

/// <summary>
/// A small line chart of recent values (newest last), with a faint fill under the line. It only draws when a new list of
/// values is assigned, so a once-a-second update costs one geometry of a few dozen points.
/// </summary>
public class Sparkline : Control
{
    public static readonly StyledProperty<IReadOnlyList<double>?> ValuesProperty = AvaloniaProperty.Register<Sparkline, IReadOnlyList<double>?>(nameof(Values));
    public static readonly StyledProperty<IBrush?> StrokeProperty = AvaloniaProperty.Register<Sparkline, IBrush?>(nameof(Stroke));
    /// <summary>Top of the scale; 0 scales to the largest value shown.</summary>
    public static readonly StyledProperty<double> MaximumProperty = AvaloniaProperty.Register<Sparkline, double>(nameof(Maximum));

    public IReadOnlyList<double>? Values { get => GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }
    public IBrush? Stroke { get => GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public double Maximum { get => GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }

    static Sparkline() => AffectsRender<Sparkline>(ValuesProperty, StrokeProperty, MaximumProperty);

    public override void Render(DrawingContext context)
    {
        if (Values is not { Count: > 1 } v || Stroke == null) return;
        double w = Bounds.Width, h = Bounds.Height - 2;
        var max = Maximum > 0 ? Maximum : Math.Max(v.Max(), 1e-9);
        Point At(int i) => new(i * w / (v.Count - 1), 1 + h - Math.Clamp(v[i] / max, 0, 1) * h);

        var line = new StreamGeometry();
        using (var g = line.Open())
        {
            g.BeginFigure(At(0), false);
            for (var i = 1; i < v.Count; i++) g.LineTo(At(i));
            g.EndFigure(false);
        }
        var area = new StreamGeometry();
        using (var g = area.Open())
        {
            g.BeginFigure(new Point(0, h + 1), true);
            for (var i = 0; i < v.Count; i++) g.LineTo(At(i));
            g.LineTo(new Point(w, h + 1));
            g.EndFigure(true);
        }
        var fill = Stroke is ISolidColorBrush s ? new SolidColorBrush(s.Color, 0.08) : null;
        context.DrawGeometry(fill, null, area);
        context.DrawGeometry(null, new Pen(Stroke, 1.5, lineJoin: PenLineJoin.Round), line);
    }
}
