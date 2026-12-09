using System.Collections.Specialized;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;

namespace PyroLauncher.Desktop.Controls;

/// <summary>
/// A row of RadioButtons with one highlight (Border.segThumb) that slides to the checked one. Only the highlight moves:
/// its position and width are two animated properties of this panel, so a switch re-arranges one Border for ~0.3 s and
/// nothing else is measured again. The buttons are styled in Theme.axaml (c|Segments > RadioButton).
/// </summary>
public class Segments : Panel
{
    public static readonly StyledProperty<double> ThumbXProperty = AvaloniaProperty.Register<Segments, double>(nameof(ThumbX));
    public static readonly StyledProperty<double> ThumbWidthProperty = AvaloniaProperty.Register<Segments, double>(nameof(ThumbWidth));

    public double ThumbX { get => GetValue(ThumbXProperty); set => SetValue(ThumbXProperty, value); }
    public double ThumbWidth { get => GetValue(ThumbWidthProperty); set => SetValue(ThumbWidthProperty, value); }

    private const double Pad = 3;
    private readonly Border _track = new() { Classes = { "segTrack" }, IsHitTestVisible = false };
    private readonly Border _thumb = new() { Classes = { "segThumb" }, IsHitTestVisible = false };
    private double _targetX = double.NaN, _targetWidth = double.NaN;
    private bool _placed;

    static Segments()
    {
        AffectsArrange<Segments>(ThumbXProperty, ThumbWidthProperty);
    }

    public Segments()
    {
        Children.Add(_track);
        Children.Add(_thumb);
    }

    protected override void ChildrenChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        base.ChildrenChanged(sender, e);
        foreach (var rb in e.NewItems?.OfType<ToggleButton>() ?? []) rb.IsCheckedChanged += OnCheckedChanged;
        foreach (var rb in e.OldItems?.OfType<ToggleButton>() ?? []) rb.IsCheckedChanged -= OnCheckedChanged;
    }

    private void OnCheckedChanged(object? sender, EventArgs e) => InvalidateArrange();

    private IEnumerable<Control> Items => Children.Where(c => c != _thumb && c != _track);

    protected override Size MeasureOverride(Size availableSize)
    {
        double w = 0, h = 0;
        foreach (var c in Items)
        {
            c.Measure(new Size(double.PositiveInfinity, Math.Max(0, availableSize.Height - 2 * Pad)));
            if (!c.IsVisible) continue;
            w += c.DesiredSize.Width;
            h = Math.Max(h, c.DesiredSize.Height);
        }
        return new Size(w + 2 * Pad, h + 2 * Pad);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var x = Pad;
        var height = Math.Max(0, finalSize.Height - 2 * Pad);
        Rect? selected = null;
        foreach (var c in Items)
        {
            if (!c.IsVisible) continue;
            var r = new Rect(x, Pad, c.DesiredSize.Width, height);
            c.Arrange(r);
            if (c is ToggleButton { IsChecked: true }) selected = r;
            x += r.Width;
        }

        _thumb.IsVisible = selected != null;
        if (selected is { } s && (s.X != _targetX || s.Width != _targetWidth))
        {
            _targetX = s.X;
            _targetWidth = s.Width;
            if (!_placed)
            {
                // The first position is set without animation; later changes slide.
                _placed = true;
                SetCurrentValue(ThumbXProperty, s.X);
                SetCurrentValue(ThumbWidthProperty, s.Width);
                Transitions =
                [
                    new DoubleTransition { Property = ThumbXProperty, Duration = TimeSpan.FromMilliseconds(280), Easing = new CubicEaseOut() },
                    new DoubleTransition { Property = ThumbWidthProperty, Duration = TimeSpan.FromMilliseconds(280), Easing = new CubicEaseOut() },
                ];
            }
            else
            {
                // Changing an arranged property from inside arrange would re-enter layout; the next pass picks it up.
                Dispatcher.UIThread.Post(() =>
                {
                    SetCurrentValue(ThumbXProperty, _targetX);
                    SetCurrentValue(ThumbWidthProperty, _targetWidth);
                });
            }
        }
        _track.Arrange(new Rect(finalSize));
        _thumb.Arrange(new Rect(ThumbX, Pad, ThumbWidth, height));
        return finalSize;
    }
}
