using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace PyroLauncher.Installer;

/// <summary>
/// Animated progress: a ring of ticks that fill clockwise as work completes, with a comet of light
/// orbiting the ring, a breathing leading tick and an eased percentage in the middle.
/// </summary>
public sealed class ProgressOrb : FrameworkElement
{
    private const int Ticks = 72;

    public static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(nameof(Progress), typeof(double),
        typeof(ProgressOrb), new PropertyMetadata(0.0));

    public double Progress { get => (double)GetValue(ProgressProperty); set => SetValue(ProgressProperty, value); }

    private readonly Stopwatch _clock = new();
    private double _shown;      // eased progress actually drawn
    private double _lastT;
    private Typeface? _face;

    public ProgressOrb()
    {
        Loaded += (_, _) => { _clock.Restart(); _lastT = 0; CompositionTarget.Rendering += OnFrame; };
        Unloaded += (_, _) => CompositionTarget.Rendering -= OnFrame;
    }

    /// <summary>Snap back to zero (new run).</summary>
    public void Reset() { _shown = 0; Progress = 0; }

    private void OnFrame(object? sender, EventArgs e)
    {
        if (!IsVisible) return;
        double t = _clock.Elapsed.TotalSeconds, dt = Math.Min(0.1, t - _lastT);
        _lastT = t;
        _shown += (Math.Clamp(Progress, 0, 1) - _shown) * Math.Min(1, dt * 5);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double size = Math.Min(ActualWidth, ActualHeight);
        if (size < 40) return;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        double outer = size / 2 - 4, inner = outer - size * 0.075;
        double t = _clock.Elapsed.TotalSeconds;

        double comet = (t / 1.8) % 1.0;                  // orbit position 0..1
        int filled = (int)Math.Floor(_shown * Ticks + 1e-6);
        double breathe = 0.5 + 0.5 * Math.Sin(t * 6);

        for (int i = 0; i < Ticks; i++)
        {
            double frac = (double)i / Ticks;
            double a = frac * Math.PI * 2 - Math.PI / 2;
            double cos = Math.Cos(a), sin = Math.Sin(a);

            // Distance behind the comet head (0 at the head, wrapping around).
            double behind = (comet - frac + 1) % 1.0;
            double glow = behind < 0.22 ? Math.Pow(1 - behind / 0.22, 2) : 0;

            double len = 1.0, thick = 2.4;
            byte level;
            if (i < filled)
            {
                level = 255;
            }
            else if (i == filled && _shown < 0.999)
            {
                level = (byte)(140 + 115 * breathe);     // leading tick breathes
                len = 1.18 + 0.12 * breathe;
            }
            else
            {
                level = (byte)(38 + 90 * glow);          // dim track, lit by the comet as it passes
                len = 1 - 0.25 * (1 - glow);
            }
            if (i < filled && glow > 0) len += 0.12 * glow; // filled ticks swell as the comet passes

            double r0 = inner + (outer - inner) * (1 - len) * 0.5, r1 = outer - (outer - inner) * (1 - len) * 0.5;
            var pen = new Pen(new SolidColorBrush(Color.FromRgb(level, level, level)), thick) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            dc.DrawLine(pen, new Point(c.X + cos * r0, c.Y + sin * r0), new Point(c.X + cos * r1, c.Y + sin * r1));
        }

        // Faint inner orbit with a small satellite dot.
        double orbit = inner - size * 0.07;
        dc.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x1E)), 1), c, orbit, orbit);
        double sa = comet * Math.PI * 2 - Math.PI / 2;
        dc.DrawEllipse(Brushes.White, null, new Point(c.X + Math.Cos(sa) * orbit, c.Y + Math.Sin(sa) * orbit), 2.6, 2.6);

        // Percentage.
        _face ??= new Typeface(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var pct = new FormattedText($"{Math.Round(_shown * 100):0}", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            _face, size * 0.2, Brushes.White, dip);
        var sign = new FormattedText("%", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            _face, size * 0.085, new SolidColorBrush(Color.FromRgb(0x8C, 0x8C, 0x8C)), dip);
        double w = pct.Width + sign.Width + 2;
        double y = c.Y - pct.Height / 2;
        dc.DrawText(pct, new Point(c.X - w / 2, y));
        dc.DrawText(sign, new Point(c.X - w / 2 + pct.Width + 2, y + pct.Baseline - sign.Baseline));
    }
}
