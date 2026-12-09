using Avalonia.Animation;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace PyroLauncher.Desktop;

/// <summary>
/// Fades between two solid brushes. A fully transparent end takes the colour of the other end, so fading
/// from Transparent (white at zero alpha) to a dark grey only changes alpha instead of passing through light grey.
/// </summary>
public sealed class BrushFade : InterpolatingTransitionBase<IBrush?>
{
    protected override IBrush? Interpolate(double progress, IBrush? from, IBrush? to)
    {
        if (from is not ISolidColorBrush && from != null || to is not ISolidColorBrush && to != null)
            return progress < 0.5 ? from : to;

        var a = Solid(from);
        var b = Solid(to);
        if (a.A == 0) a = Color.FromArgb(0, b.R, b.G, b.B);
        if (b.A == 0) b = Color.FromArgb(0, a.R, a.G, a.B);
        return new ImmutableSolidColorBrush(Color.FromArgb(
            Lerp(a.A, b.A, progress), Lerp(a.R, b.R, progress), Lerp(a.G, b.G, progress), Lerp(a.B, b.B, progress)));
    }

    /// <summary>The brush's colour with its opacity folded into alpha; no brush counts as fully transparent.</summary>
    private static Color Solid(IBrush? brush) => brush is ISolidColorBrush s
        ? Color.FromArgb((byte)Math.Round(s.Color.A * s.Opacity), s.Color.R, s.Color.G, s.Color.B)
        : Colors.Transparent;

    private static byte Lerp(byte x, byte y, double t) => (byte)Math.Clamp(Math.Round(x + (y - x) * t), 0, 255);
}
