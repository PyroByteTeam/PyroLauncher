using System.Collections.Concurrent;
using PyroLauncher.Core;

namespace PyroLauncher.UI;

/// <summary>The moments the launcher makes a sound. The names (lower case) are the file names of the built-in sounds.</summary>
public enum SoundKind { Click, Navigate, Toggle, Notification, Success, Error, Launch, Lobby }

/// <summary>A built-in set with one sound per <see cref="SoundKind"/> (see tools/generate-sounds.cs).</summary>
public record SoundPack(string Id, string Name);

/// <summary>Launcher sounds: which sound each event uses, how loud, and when it plays.</summary>
public static partial class SoundService
{
    private const long MaxUploadBytes = 10 * 1024 * 1024;
    private const int RepeatGapMs = 45;

    public static readonly IReadOnlyList<SoundPack> Packs =
    [
        new("soft", "Soft"), new("bubble", "Bubble"), new("tactile", "Tactile"), new("ember", "Ember"),
    ];

    private static readonly ConcurrentDictionary<string, AudioClip> Clips = new();
    private static readonly long[] LastPlayed = new long[Enum.GetValues<SoundKind>().Length];

    private static SoundSettings S => SettingsService.Current.Sounds;
    private static string CustomDir => Path.Combine(AppPaths.Root, "sounds");

    private static string Key(SoundKind kind) => kind.ToString().ToLowerInvariant();

    public static SoundChoice Choice(SoundKind kind)
    {
        if (!S.Events.TryGetValue(Key(kind), out var c) || c == null) S.Events[Key(kind)] = c = new SoundChoice();
        return c;
    }

    // ---------- playing ----------

    /// <summary>Plays the sound of an event, if sounds and that event are on. Safe to call from any thread.</summary>
    public static void Play(SoundKind kind)
    {
        if (!S.Enabled || !Choice(kind).Enabled) return;
        var now = Environment.TickCount64;
        if (now - Interlocked.Exchange(ref LastPlayed[(int)kind], now) < RepeatGapMs) return;
        Start(kind);
    }

    /// <summary>Plays it even while it is turned off: the play button on the Sounds page.</summary>
    public static void Preview(SoundKind kind) => Start(kind);

    /// <summary>Plays an event's sound from a built-in pack without choosing that pack (onboarding).</summary>
    public static void PreviewPack(string pack, SoundKind kind) => Start(kind, pack);

    // A gentle curve, so the lower half of the sliders stays usable.
    private static double Gain(int volume) =>
        Math.Pow(Math.Clamp(S.MasterVolume, 0, 100) / 100.0 * (Math.Clamp(volume, 0, 100) / 100.0), 1.5);

    /// <summary>Plays a sound from the library: the play button in its list.</summary>
    public static void PreviewSound(CustomSound sound)
    {
        if (PathOf(sound) is not { } path) return;
        var gain = Gain(100);
        Task.Run(() =>
        {
            try { AudioOutput.Play(Load(SoundKind.Click, Packs[0].Id, path).Scaled(gain)); }
            catch (Exception ex) { Log.Warn($"Sound {sound.Name} failed: {ex.Message}"); }
        });
    }

    private static void Start(SoundKind kind, string? packOverride = null)
    {
        var choice = Choice(kind);
        var gain = Gain(choice.Volume);
        if (gain <= 0) return;
        var id = packOverride ?? choice.Pack;
        var custom = Find(id) is { } sound ? PathOf(sound) : null;
        var pack = Packs.Any(p => p.Id == id) ? id : Packs[0].Id;
        Task.Run(() =>
        {
            try { AudioOutput.Play(Load(kind, pack, custom).Scaled(gain)); }
            catch (Exception ex) { Log.Warn($"Sound {kind} failed: {ex.Message}"); }
        });
    }

    private static AudioClip Load(SoundKind kind, string pack, string? custom)
    {
        if (custom != null)
        {
            return Clips.GetOrAdd(custom, path =>
            {
                using var file = File.OpenRead(path);
                return AudioClip.Decode(file, Path.GetExtension(path));
            });
        }
        return Clips.GetOrAdd($"Sounds/{pack}/{Key(kind)}.wav", name =>
        {
            var assembly = typeof(SoundService).Assembly;
            // MSBuild writes the folder part of the name with the build machine's separator.
            var resource = assembly.GetManifestResourceNames().First(r => r.Replace('\\', '/') == name);
            using var stream = assembly.GetManifestResourceStream(resource)!;
            return AudioClip.Decode(stream, ".wav");
        });
    }

    // ---------- one sound for things that happen together ----------

    private static readonly object FeedbackGate = new();
    private static int _pendingRank = -1;
    private static SoundKind _pending;
    private static int _lastRank;
    private static long _lastFeedback;

    private static int Rank(SoundKind kind) => kind switch
    {
        SoundKind.Lobby => 3,
        SoundKind.Error => 2,
        SoundKind.Success => 1,
        _ => 0,
    };

    /// <summary>
    /// For messages and results. One event often reports itself twice (a toast and an OS notification), so calls close
    /// together play only the most specific sound: lobby, then error, then success, then plain notification.
    /// Events that are turned off don't take part, so they can't silence one that is on.
    /// </summary>
    public static void Feedback(SoundKind kind)
    {
        if (!Choice(kind).Enabled) return;
        var rank = Rank(kind);
        lock (FeedbackGate)
        {
            if (rank <= _lastRank && Environment.TickCount64 - _lastFeedback < 400) return;
            var waiting = _pendingRank >= 0;
            if (rank > _pendingRank) { _pendingRank = rank; _pending = kind; }
            if (waiting) return;
        }
        _ = Task.Delay(60).ContinueWith(_ =>
        {
            SoundKind play;
            lock (FeedbackGate)
            {
                play = _pending;
                _lastRank = _pendingRank;
                _lastFeedback = Environment.TickCount64;
                _pendingRank = -1;
            }
            Play(play);
        }, TaskScheduler.Default);
    }
}
