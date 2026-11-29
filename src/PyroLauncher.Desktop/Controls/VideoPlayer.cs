using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using PyroLauncher.Core;
using PyroLauncher.UI;

namespace PyroLauncher.Desktop.Controls;

/// <summary>
/// A muted, endlessly looping video, decoded by an FFmpeg process that writes BMP frames to its standard output.
/// Frames are paced here, not by FFmpeg: while <see cref="Paused"/> nothing is read, the pipe fills and FFmpeg waits.
/// </summary>
public sealed class VideoPlayer : IBackgroundPlayer
{
    private const int Fps = 30;
    private const int MaxWidth = 1280;
    private const int MaxFrameBytes = 64 * 1024 * 1024;

    private readonly Process _process;
    private readonly Action<Bitmap> _show;
    private readonly ManualResetEventSlim _running = new(true);
    private readonly WriteableBitmap?[] _surfaces = new WriteableBitmap?[2];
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
    public VideoPlayer(string ffmpeg, string path, Action<Bitmap> show)
    {
        Path = path;
        _show = show;
        var psi = new ProcessStartInfo(ffmpeg)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        // Themes can be imported from other people: the container is fixed by the extension and only local files may be
        // opened, so a video can't make FFmpeg read playlists or contact servers.
        var format = System.IO.Path.GetExtension(path).ToLowerInvariant() is ".webm" or ".mkv" ? "matroska" : "mov";
        string[] args =
        [
            "-hide_banner", "-loglevel", "error", "-nostdin",
            "-protocol_whitelist", "file,pipe", "-f", format, "-stream_loop", "-1", "-i", path,
            "-map", "0:v:0", "-an", "-sn", "-dn",
            // vflip: BMP stores rows bottom-up, so flipping first leaves them top-down in the output.
            "-vf", $"fps={Fps},scale=w='min({MaxWidth},iw)':h=-2,format=bgra,vflip",
            "-f", "image2pipe", "-c:v", "bmp", "pipe:1",
        ];
        foreach (var a in args) psi.ArgumentList.Add(a);
        _process = Process.Start(psi) ?? throw new InvalidOperationException("FFmpeg did not start");
        new Thread(ReadFrames) { IsBackground = true, Name = "Background video" }.Start();
    }

    private void ReadFrames()
    {
        var errors = _process.StandardError.ReadToEndAsync();
        var frames = 0;
        try
        {
            var output = _process.StandardOutput.BaseStream;
            var header = new byte[26];
            var buffers = new byte[2][];
            var next = 0;
            var clock = Stopwatch.StartNew();
            double due = 0;
            while (!_disposed)
            {
                _running.Wait();
                if (_disposed) break;
                output.ReadExactly(header);
                var size = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(2));
                var offset = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(10));
                var width = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(18));
                var height = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(22));
                if (header[0] != 'B' || header[1] != 'M' || size is <= 54 or > MaxFrameBytes || offset < header.Length
                    || width <= 0 || height <= 0 || offset + (long)width * height * 4 > size)
                    throw new InvalidDataException("Unexpected video frame");

                // Two buffers: one may still be waiting for the UI thread while the next frame is read.
                var buffer = buffers[next];
                if (buffer == null || buffer.Length != size - header.Length) buffer = buffers[next] = new byte[size - header.Length];
                output.ReadExactly(buffer);
                frames++;

                due += 1000.0 / Fps;
                var wait = due - clock.Elapsed.TotalMilliseconds;
                if (wait > 1) Thread.Sleep((int)wait);
                else if (wait < -500) due = clock.Elapsed.TotalMilliseconds; // after a pause or a stall: don't race to catch up

                // Drop the frame when the UI thread hasn't taken the previous one yet.
                if (Interlocked.CompareExchange(ref _pending, 1, 0) != 0) continue;
                var pixels = offset - header.Length;
                Dispatcher.UIThread.Post(() => Present(buffer, pixels, width, height), Avalonia.Threading.DispatcherPriority.Background);
                next ^= 1;
            }
        }
        catch (Exception ex)
        {
            if (_disposed) return;
            var detail = errors.Wait(1000) ? errors.Result.Trim() : "";
            Log.Error($"Background video {Path} stopped after {frames} frames: {ex.Message} {detail}");
            if (frames == 0) Dialogs.Toast(L.T("Couldn't play the background video."), true);
        }
    }

    private void Present(byte[] buffer, int offset, int width, int height)
    {
        try
        {
            if (_disposed) return;
            _surface ^= 1;
            var surface = _surfaces[_surface];
            if (surface == null || surface.PixelSize.Width != width || surface.PixelSize.Height != height)
            {
                surface?.Dispose();
                surface = _surfaces[_surface] = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            }
            using (var fb = surface.Lock())
                for (var y = 0; y < height; y++)
                    Marshal.Copy(buffer, offset + y * width * 4, fb.Address + y * fb.RowBytes, width * 4);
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
        _running.Set();
        try
        {
            _process.Kill();
            _process.WaitForExit(1000); // releases the video file, so it can be deleted
        }
        catch { /* already gone */ }
        _process.Dispose();
        foreach (var s in _surfaces) s?.Dispose();
    }
}
