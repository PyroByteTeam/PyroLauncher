using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;
using DispatcherTimer = Avalonia.Threading.DispatcherTimer;
using PyroLauncher.Core;

namespace PyroLauncher.Desktop;

/// <summary>
/// Gives memory back to the system while the launcher sits hidden or minimized (usually while the game runs and needs it).
/// Caches the pages use stay in place, so nothing has to be scanned or downloaded again when the window comes back.
/// </summary>
internal static class MemoryTrim
{
    private static DispatcherTimer? _timer;

    /// <summary>Called when the main window is hidden/minimized or shown again; trims after it has stayed out of sight a moment.</summary>
    public static void OnBackground(bool hidden)
    {
        _timer?.Stop();
        if (!hidden) return;
        if (_timer == null)
        {
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            _timer.Tick += (_, _) =>
            {
                _timer.Stop();
                Trim();
            };
        }
        _timer.Start();
    }

    private static void Trim()
    {
        try
        {
            var before = GC.GetTotalMemory(false);
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            // Aggressive also decommits the freed heap memory instead of keeping it reserved for later.
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            if (OperatingSystem.IsWindows())
            {
                using var self = Process.GetCurrentProcess();
                SetProcessWorkingSetSize(self.Handle, -1, -1);
            }
            Log.Info($"Memory trimmed while in background: managed heap {before / 1048576} MB -> {GC.GetTotalMemory(false) / 1048576} MB");
        }
        catch (Exception ex) { Log.Warn($"Memory trim failed: {ex.Message}"); }
    }

    [DllImport("kernel32.dll")]
    private static extern bool SetProcessWorkingSetSize(IntPtr process, nint minimum, nint maximum);
}
