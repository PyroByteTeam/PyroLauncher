using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using PyroLauncher.Core;

namespace PyroLauncher.Desktop.Controls;

/// <summary>
/// Animated status mark for the start-up check: a faint ring while waiting, a spinning arc while running, and on a result a
/// coloured disc that pops in with a ripple before its tick, "!" or cross is drawn stroke by stroke.
/// </summary>
public class CheckGlyph : Control
{
    public static readonly StyledProperty<CheckState> StateProperty =
        AvaloniaProperty.Register<CheckGlyph, CheckState>(nameof(State));

    public CheckState State
    {
        get => GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }

    private static readonly Color OkColor = Color.Parse("#FF4CC38A");
    private static readonly Color WarnColor = Color.Parse("#FFE8C468");
    private static readonly Color ErrorColor = Color.Parse("#FFFF6B6B");
    private static readonly Color MarkColor = Color.Parse("#FF0B0B0B");

    /// <summary>Length of the result animation.</summary>
    private const double ResultSeconds = 0.75;
    private const double SpinTurnsPerSecond = 1.1;

    private TimeSpan? _start;
    private double _elapsed;
    private bool _frameQueued;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != StateProperty) return;
        _start = null;
        _elapsed = 0;
        QueueFrame();
        InvalidateVisual();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        QueueFrame();
    }

    private bool Animating => State == CheckState.Running || (State is CheckState.Ok or CheckState.Warning or CheckState.Error && _elapsed < ResultSeconds);

    private void QueueFrame()
    {
        if (_frameQueued || TopLevel.GetTopLevel(this) is not { } top) return;
        _frameQueued = true;
        top.RequestAnimationFrame(OnFrame);
    }

    private void OnFrame(TimeSpan now)
    {
        _frameQueued = false;
        _start ??= now;
        _elapsed = (now - _start.Value).TotalSeconds;
        InvalidateVisual();
        if (Animating) QueueFrame();
    }

    public override void Render(DrawingContext ctx)
    {
        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size <= 0) return;
        var c = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var stroke = Math.Max(1.5, size / 11);
        var r = size / 2 - stroke / 2;

        switch (State)
        {
            case CheckState.Pending:
                ctx.DrawEllipse(null, new Pen(Brush("Line2", Colors.Gray), stroke * 0.8), c, r, r);
                break;

            case CheckState.Running:
            {
                ctx.DrawEllipse(null, new Pen(Brush("Line", Colors.DimGray), stroke), c, r, r);
                var angle = _elapsed * SpinTurnsPerSecond * 360;
                // The arc breathes between a quarter and a half turn.
                var sweep = 90 + 80 * (0.5 + 0.5 * Math.Sin(_elapsed * 4));
                ctx.DrawGeometry(null, new Pen(Brush("Accent", Colors.White), stroke, lineCap: PenLineCap.Round), Arc(c, r, angle, sweep));
                break;
            }

            default:
                DrawResult(ctx, c, size, stroke);
                break;
        }
    }

    private void DrawResult(DrawingContext ctx, Point c, double size, double stroke)
    {
        var color = State switch { CheckState.Ok => OkColor, CheckState.Warning => WarnColor, _ => ErrorColor };
        var t = Math.Min(1, _elapsed / ResultSeconds);
        var r = size / 2;

        // Ripple: a ring that grows out of the disc and fades.
        var ripple = Math.Min(1, t / 0.8);
        if (ripple < 1)
        {
            var rr = r * (0.9 + 0.45 * EaseOut(ripple));
            var alpha = (byte)(110 * (1 - ripple));
            ctx.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B)), stroke * 0.7), c, rr, rr);
        }

        var pop = EaseOutBack(Math.Min(1, t / 0.45));
        var dr = r * pop;
        if (dr > 0) ctx.DrawEllipse(new SolidColorBrush(color), null, c, dr, dr);

        var draw = EaseInOut(Math.Clamp((t - 0.3) / 0.7, 0, 1));
        if (draw <= 0) return;
        var pen = new Pen(new SolidColorBrush(MarkColor), stroke * 1.15, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        var o = new Point(c.X - r, c.Y - r);
        Point P(double x, double y) => new(o.X + x * size, o.Y + y * size);

        switch (State)
        {
            case CheckState.Ok:
                DrawPolyline(ctx, pen, [P(0.28, 0.52), P(0.44, 0.67), P(0.73, 0.36)], draw);
                break;
            case CheckState.Warning:
                DrawPolyline(ctx, pen, [P(0.5, 0.26), P(0.5, 0.58)], Math.Min(1, draw / 0.75));
                if (draw > 0.8) ctx.DrawEllipse(new SolidColorBrush(MarkColor), null, P(0.5, 0.74), stroke * 0.7, stroke * 0.7);
                break;
            default:
                DrawPolyline(ctx, pen, [P(0.33, 0.33), P(0.67, 0.67)], Math.Min(1, draw * 2));
                if (draw > 0.5) DrawPolyline(ctx, pen, [P(0.67, 0.33), P(0.33, 0.67)], (draw - 0.5) * 2);
                break;
        }
    }

    /// <summary>Draws the first <paramref name="part"/> (0-1) of the polyline's length.</summary>
    private static void DrawPolyline(DrawingContext ctx, Pen pen, Point[] points, double part)
    {
        double total = 0;
        for (var i = 1; i < points.Length; i++) total += Distance(points[i - 1], points[i]);
        var left = total * part;
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            g.BeginFigure(points[0], false);
            for (var i = 1; i < points.Length && left > 0; i++)
            {
                var len = Distance(points[i - 1], points[i]);
                var f = Math.Min(1, left / len);
                g.LineTo(points[i - 1] + (points[i] - points[i - 1]) * f);
                left -= len;
            }
            g.EndFigure(false);
        }
        ctx.DrawGeometry(null, pen, geo);
    }

    private static Geometry Arc(Point c, double r, double startDeg, double sweepDeg)
    {
        static Point At(Point c, double r, double deg) =>
            new(c.X + r * Math.Cos(deg * Math.PI / 180), c.Y + r * Math.Sin(deg * Math.PI / 180));
        var geo = new StreamGeometry();
        using var g = geo.Open();
        g.BeginFigure(At(c, r, startDeg), false);
        g.ArcTo(At(c, r, startDeg + sweepDeg), new Size(r, r), 0, sweepDeg > 180, SweepDirection.Clockwise);
        g.EndFigure(false);
        return geo;
    }

    private IBrush Brush(string key, Color fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var v) && v is IBrush b ? b : new SolidColorBrush(fallback);

    private static double Distance(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
    private static double EaseOut(double t) => 1 - Math.Pow(1 - t, 3);
    private static double EaseInOut(double t) => t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;

    private static double EaseOutBack(double t)
    {
        const double k = 1.70158;
        return 1 + (k + 1) * Math.Pow(t - 1, 3) + k * Math.Pow(t - 1, 2);
    }
}
