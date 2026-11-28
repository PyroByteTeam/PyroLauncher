using System.Diagnostics;
using System.Runtime.InteropServices;
using PyroLauncher.Core;

namespace PyroLauncher.UI;

/// <summary>
/// Plays a clip with what the OS already has, so no native audio library is shipped: winmm on Windows (several sounds
/// mix), afplay on macOS, and pw-play, paplay or aplay on Linux. <see cref="Play"/> blocks until the sound has ended.
/// </summary>
internal static class AudioOutput
{
    /// <summary>Clicking quickly must not pile up sounds: beyond this many at once, new ones are skipped.</summary>
    private static readonly SemaphoreSlim Voices = new(4);
    private static bool _warned;

    public static void Play(AudioClip clip)
    {
        if (!Voices.Wait(0)) return;
        try
        {
            if (OperatingSystem.IsWindows()) PlayWindows(clip);
            else PlayWithCommand(clip);
        }
        catch (Exception ex)
        {
            if (!_warned) Log.Warn("Playing a sound failed: " + ex.Message);
            _warned = true; // e.g. no audio device: one line in the log is enough
        }
        finally { Voices.Release(); }
    }

    // ---------- macOS and Linux ----------

    private static string? _player;

    private static void PlayWithCommand(AudioClip clip)
    {
        _player ??= OperatingSystem.IsMacOS() ? "/usr/bin/afplay" : Find("pw-play", "paplay", "aplay") ?? "";
        if (_player.Length == 0) throw new InvalidOperationException("No audio player found (pw-play, paplay or aplay)");
        var file = Path.Combine(Path.GetTempPath(), $"pyrolauncher-{Guid.NewGuid():N}.wav");
        File.WriteAllBytes(file, clip.ToWav());
        try
        {
            var psi = new ProcessStartInfo(_player) { UseShellExecute = false };
            psi.ArgumentList.Add(file);
            using var p = Process.Start(psi);
            if (p != null && !p.WaitForExit(AudioClip.MaxSeconds * 1000 + 3000)) p.Kill();
        }
        finally { try { File.Delete(file); } catch { /* temp folder */ } }
    }

    private static string? Find(params string[] names) =>
        names.SelectMany(n => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries)
                .Where(Path.IsPathFullyQualified).Select(d => Path.Combine(d, n)))
            .FirstOrDefault(File.Exists);

    // ---------- Windows ----------

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveFormat
    {
        public ushort FormatTag, Channels;
        public uint SamplesPerSec, AvgBytesPerSec;
        public ushort BlockAlign, BitsPerSample, Size;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHeader
    {
        public IntPtr Data;
        public uint BufferLength, BytesRecorded;
        public IntPtr User;
        public uint Flags, Loops;
        public IntPtr Next, Reserved;
    }

    private const uint WaveMapper = unchecked((uint)-1);
    private const uint Done = 0x1;

    [DllImport("winmm.dll")] private static extern int waveOutOpen(out IntPtr handle, uint device, ref WaveFormat format, IntPtr callback, IntPtr instance, uint flags);
    [DllImport("winmm.dll")] private static extern int waveOutPrepareHeader(IntPtr handle, IntPtr header, int size);
    [DllImport("winmm.dll")] private static extern int waveOutUnprepareHeader(IntPtr handle, IntPtr header, int size);
    [DllImport("winmm.dll")] private static extern int waveOutWrite(IntPtr handle, IntPtr header, int size);
    [DllImport("winmm.dll")] private static extern int waveOutReset(IntPtr handle);
    [DllImport("winmm.dll")] private static extern int waveOutClose(IntPtr handle);

    private static void Check(int result, string call)
    {
        if (result != 0) throw new InvalidOperationException($"{call} returned {result}");
    }

    private static void PlayWindows(AudioClip clip)
    {
        var pcm = clip.ToPcmBytes();
        var format = new WaveFormat
        {
            FormatTag = 1,
            Channels = (ushort)clip.Channels,
            SamplesPerSec = (uint)clip.Rate,
            AvgBytesPerSec = (uint)(clip.Rate * clip.Channels * 2),
            BlockAlign = (ushort)(clip.Channels * 2),
            BitsPerSample = 16,
        };
        Check(waveOutOpen(out var handle, WaveMapper, ref format, IntPtr.Zero, IntPtr.Zero, 0), nameof(waveOutOpen));
        var size = Marshal.SizeOf<WaveHeader>();
        // The driver keeps pointers to both until the header is unprepared, so they live in unmanaged memory.
        var data = Marshal.AllocHGlobal(pcm.Length);
        var header = Marshal.AllocHGlobal(size);
        var prepared = false;
        try
        {
            Marshal.Copy(pcm, 0, data, pcm.Length);
            Marshal.StructureToPtr(new WaveHeader { Data = data, BufferLength = (uint)pcm.Length }, header, false);
            Check(waveOutPrepareHeader(handle, header, size), nameof(waveOutPrepareHeader));
            prepared = true;
            Check(waveOutWrite(handle, header, size), nameof(waveOutWrite));
            var flags = (int)Marshal.OffsetOf<WaveHeader>(nameof(WaveHeader.Flags));
            var deadline = Environment.TickCount64 + AudioClip.MaxSeconds * 1000 + 2000;
            while ((Marshal.ReadInt32(header, flags) & Done) == 0 && Environment.TickCount64 < deadline) Thread.Sleep(10);
        }
        finally
        {
            waveOutReset(handle);
            if (prepared) waveOutUnprepareHeader(handle, header, size);
            waveOutClose(handle);
            Marshal.FreeHGlobal(header);
            Marshal.FreeHGlobal(data);
        }
    }
}
