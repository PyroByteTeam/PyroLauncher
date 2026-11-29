using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using PyroLauncher.Core;
using PyroLauncher.UI;
using SkiaSharp;

namespace PyroLauncher.Desktop.Controls;

/// <summary>A moving background that is playing.</summary>
public interface IBackgroundPlayer : IDisposable
{
    string Path { get; }
    bool Paused { set; }
}

/// <summary>
/// An endlessly looping animated GIF or WebP, decoded one frame at a time on its own thread. Unlike
/// <see cref="AnimatedBitmap"/>, which keeps every frame in memory for small pictures, this works at any size and length.
/// </summary>
public sealed class AnimationPlayer : IBackgroundPlayer
{
    private const long MaxFrameBytes = 128 * 1024 * 1024;

    private readonly Action<Bitmap> _show;
    private readonly ManualResetEventSlim _running = new(true);
    private readonly ManualResetEventSlim _stop = new(false);
    private readonly WriteableBitmap?[] _surfaces = new WriteableBitmap?[2];
    private readonly Thread _thread;
    private int _surface;
    private int _pending;
    private volatile bool _disposed;

    public string Path { get; }

    public bool Paused
    {
        set
        {
            if (_disposed) return;
            if (value) _running.Reset();
            else _running.Set();
        }
    }

    /// <param name="show">Called on the UI thread for every new frame.</param>
    public AnimationPlayer(string path, Action<Bitmap> show)
    {
        Path = path;
        _show = show;
        _thread = new Thread(Play) { IsBackground = true, Name = "Background animation" };
        _thread.Start();
    }

    /// <summary>True for a GIF or WebP with more than one frame; still pictures are shown as ordinary images.</summary>
    public static bool IsAnimated(string path)
    {
        if (System.IO.Path.GetExtension(path).ToLowerInvariant() is not (".gif" or ".webp")) return false;
        try
        {
            using var codec = Open(path);
            return codec is { FrameCount: > 1 };
        }
        catch (Exception ex)
        {
            Log.Warn($"Reading {path} failed: {ex.Message}");
            return false;
        }
    }

    /// <summary>The file stays deletable while it plays, so removing a background or theme leaves nothing behind.</summary>
    private static SKCodec? Open(string path) => SKCodec.Create(new SKManagedStream(
        new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete), true));

    private void Play()
    {
        try
        {
            using var codec = Open(Path) ?? throw new InvalidDataException("Not an image");
            var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            if ((long)info.Width * info.Height * 4 > MaxFrameBytes) throw new InvalidDataException("The animation is too large");
            var frames = codec.FrameInfo;

            // The frame being drawn, the last one later frames can build on, and two for the UI thread to copy from.
            var canvas = GC.AllocateArray<byte>(info.BytesSize, pinned: true);
            var prior = new byte[info.BytesSize];
            var buffers = new[] { new byte[info.BytesSize], new byte[info.BytesSize] };
            var priorIndex = -1;
            var next = 0;
            var clock = Stopwatch.StartNew();
            double due = 0;
            for (var i = 0; !_disposed; i = (i + 1) % frames.Length)
            {
                _running.Wait();
                if (_disposed) break;

                var required = frames[i].RequiredFrame;
                var priorFrame = -1;
                if (required >= 0 && required == priorIndex)
                {
                    prior.CopyTo(canvas, 0);
                    priorFrame = required;
                }
                else Array.Clear(canvas);
                var result = codec.GetPixels(info, Marshal.UnsafeAddrOfPinnedArrayElement(canvas, 0), new SKCodecOptions(i, priorFrame));
                if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
                    throw new InvalidDataException($"Frame {i}: {result}");
                // A frame that is undone after it was shown is not something to build on.
                if (frames[i].DisposalMethod != SKCodecAnimationDisposalMethod.RestorePrevious)
                {
                    canvas.CopyTo(prior, 0);
                    priorIndex = i;
                }

                var wait = due - clock.Elapsed.TotalMilliseconds;
                if (wait > 1 && _stop.Wait((int)wait)) break;
                if (wait < -500) due = clock.Elapsed.TotalMilliseconds; // after a pause: don't race to catch up
                // Same as browsers: tiny or zero delays mean "default speed".
                due += frames[i].Duration <= 10 ? 100 : Math.Max(frames[i].Duration, 20);

                // Drop the frame when the UI thread hasn't taken the previous one yet.
                if (Interlocked.CompareExchange(ref _pending, 1, 0) != 0) continue;
                var buffer = buffers[next];
                canvas.CopyTo(buffer, 0);
                Dispatcher.UIThread.Post(() => Present(buffer, info.Width, info.Height), Avalonia.Threading.DispatcherPriority.Background);
                next ^= 1;
            }
        }
        catch (Exception ex)
        {
            if (_disposed) return;
            Log.Error($"Background animation {Path} stopped: {ex.Message}");
            Dispatcher.UIThread.Post(() => Dialogs.Toast(L.T("Couldn't play the animated background."), true));
        }
    }

    private void Present(byte[] buffer, int width, int height)
    {
        try
        {
            if (_disposed) return;
            _surface ^= 1;
            var surface = _surfaces[_surface] ??=
                new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            using (var fb = surface.Lock())
                for (var y = 0; y < height; y++)
                    Marshal.Copy(buffer, y * width * 4, fb.Address + y * fb.RowBytes, width * 4);
            _show(surface);
        }
        finally
        {
            Interlocked.Exchange(ref _pending, 0);
        }
    }

    /// <summary>Call on the UI thread, after the last frame has been taken off screen.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _stop.Set();
        _running.Set();
        _thread.Join(1000);
        foreach (var s in _surfaces) s?.Dispose();
    }
}
