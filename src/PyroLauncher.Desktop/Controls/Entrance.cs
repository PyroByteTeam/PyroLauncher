using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Styling;

namespace PyroLauncher.Desktop.Controls;

/// <summary>
/// Plays the entry animations for the classes <c>enter</c>, <c>st0</c>…<c>st8</c> (see <see cref="Stagger"/>) and
/// <c>toast</c> when a control is loaded. Style animations on class selectors would be set up, waiting for the class, on
/// every control in the window; checking the classes once on load costs nothing for the controls that have none.
/// </summary>
public static class Entrance
{
    /// <summary>Fade in and rise 10 px; step n starts 28 ms later than step n - 1 (step 0 is <c>enter</c>).</summary>
    private static readonly Animation[] Steps = Enumerable.Range(0, Stagger.Steps + 1).Select(i => Rise(TimeSpan.FromMilliseconds(28 * i))).ToArray();

    private static readonly Animation Toast = new()
    {
        Duration = TimeSpan.FromMilliseconds(350),
        Easing = new BackEaseOut(),
        Children =
        {
            new KeyFrame { Cue = new Cue(0), Setters = { new Setter(Visual.OpacityProperty, 0d), new Setter(TranslateTransform.XProperty, 48d) } },
            new KeyFrame { Cue = new Cue(1), Setters = { new Setter(Visual.OpacityProperty, 1d), new Setter(TranslateTransform.XProperty, 0d) } },
        },
    };

    private static Animation Rise(TimeSpan delay) => new()
    {
        Duration = TimeSpan.FromMilliseconds(320),
        Delay = delay,
        FillMode = FillMode.Backward,
        Easing = new CubicEaseOut(),
        Children =
        {
            new KeyFrame { Cue = new Cue(0), Setters = { new Setter(Visual.OpacityProperty, 0d), new Setter(TranslateTransform.YProperty, 10d) } },
            new KeyFrame { Cue = new Cue(1), Setters = { new Setter(Visual.OpacityProperty, 1d), new Setter(TranslateTransform.YProperty, 0d) } },
        },
    };

    /// <summary>Hooks the load handler for every control; call once at startup.</summary>
    public static void Register() => Control.LoadedEvent.AddClassHandler<Control>(OnLoaded);

    private static void OnLoaded(Control c, RoutedEventArgs e)
    {
        if (c.Classes.Count == 0) return;
        foreach (var k in c.Classes)
        {
            if (k == "enter") { Play(c, 0); return; }
            if (k == "toast") { _ = Toast.RunAsync(c); return; }
            if (k.Length == 3 && k[0] == 's' && k[1] == 't' && k[2] is >= '0' and <= '9') { Play(c, k[2] - '0'); return; }
        }
    }

    /// <summary>Plays the rise of stagger step <paramref name="step"/> (0 = no delay) on <paramref name="c"/>.</summary>
    public static void Play(Control c, int step) => _ = Steps[Math.Clamp(step, 0, Stagger.Steps)].RunAsync(c);
}
