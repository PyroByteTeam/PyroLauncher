using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace PyroLauncher.Desktop.Controls;

/// <summary>
/// Hooks every <see cref="ProgressBar"/> globally and only gives it the <c>:indeterminate</c> state (which runs the
/// animation) while it is effectively visible, since the animation otherwise keeps running on hidden bars.
/// </summary>
public static class IdleProgress
{
    private static readonly HashSet<ProgressBar> Loaded = [];
    private static bool _refreshQueued;

    /// <summary>Call once on the UI thread at startup.</summary>
    public static void Install()
    {
        Control.LoadedEvent.AddClassHandler<ProgressBar>((bar, _) => { Loaded.Add(bar); Apply(bar); }, RoutingStrategies.Direct);
        Control.UnloadedEvent.AddClassHandler<ProgressBar>((bar, _) => Loaded.Remove(bar), RoutingStrategies.Direct);
        ProgressBar.IsIndeterminateProperty.Changed.AddClassHandler<ProgressBar>((bar, _) =>
        {
            Apply(bar);
            QueueRefresh();
        });
        Visual.IsVisibleProperty.Changed.AddClassHandler<Visual>((_, _) => QueueRefresh());
    }

    /// <summary>Effective visibility is updated after the change notification, so re-check once the dispatcher gets to it.</summary>
    private static void QueueRefresh()
    {
        if (_refreshQueued || Loaded.Count == 0) return;
        _refreshQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _refreshQueued = false;
            foreach (var bar in Loaded) Apply(bar);
        }, DispatcherPriority.Render);
    }

    private static void Apply(ProgressBar bar) =>
        ((IPseudoClasses)bar.Classes).Set(":indeterminate", bar.IsIndeterminate && bar.IsEffectivelyVisible && bar.IsAttachedToVisualTree());
}
