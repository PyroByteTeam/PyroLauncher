using System.Security.Cryptography;
using PyroLauncher.Core;

namespace PyroLauncher.UI;

/// <summary>The user's own sounds and packs.</summary>
public static partial class SoundService
{
    private const string CustomPrefix = "custom:";

    // ---------- sounds ----------

    public static IReadOnlyList<CustomSound> Library => S.Library;

    /// <summary>How an event or a pack refers to a library sound.</summary>
    public static string Ref(CustomSound sound) => CustomPrefix + sound.Id;

    public static CustomSound? Find(string reference) =>
        reference.StartsWith(CustomPrefix, StringComparison.Ordinal)
            ? S.Library.FirstOrDefault(s => s.Id == reference[CustomPrefix.Length..])
            : null;

    /// <summary>The file of a library sound, or null when it has gone missing.</summary>
    public static string? PathOf(CustomSound sound)
    {
        var path = Path.Combine(CustomDir, Path.GetFileName(sound.File));
        return File.Exists(path) ? path : null;
    }

    /// <summary>A reference that can be played: a built-in pack or a library sound; anything else becomes the default.</summary>
    private static string Valid(string? reference) =>
        reference != null && (Packs.Any(p => p.Id == reference) || Find(reference) != null) ? reference : Packs[0].Id;

    /// <summary>Checks the file and copies it into the library. A file that is in it already isn't added twice.</summary>
    public static CustomSound AddSound(string source, string? name = null)
    {
        var ext = Path.GetExtension(source).ToLowerInvariant();
        if (ext is not (".mp3" or ".ogg")) throw new InvalidDataException(L.T("Only MP3 and OGG files can be used."));
        if (new FileInfo(source).Length > MaxUploadBytes) throw new InvalidDataException(L.T("The sound file is too large (10 MB max)."));
        using (var stream = File.OpenRead(source)) AudioClip.Decode(stream, ext); // throws when it can't be played

        var hash = SHA256.HashData(File.ReadAllBytes(source));
        if (S.Library.FirstOrDefault(s => PathOf(s) is { } p && SHA256.HashData(File.ReadAllBytes(p)).SequenceEqual(hash)) is { } existing)
            return existing;

        Directory.CreateDirectory(CustomDir);
        var id = Guid.NewGuid().ToString("N")[..12];
        var sound = new CustomSound { Id = id, File = id + ext, Name = name ?? Path.GetFileName(source) };
        File.Copy(source, Path.Combine(CustomDir, sound.File), true);
        S.Library.Add(sound);
        return sound;
    }

    /// <summary>How many events and packs use the sound.</summary>
    public static (int Events, int Packs) Uses(CustomSound sound)
    {
        var reference = Ref(sound);
        return (Enum.GetValues<SoundKind>().Count(k => Choice(k).Pack == reference),
            S.Packs.Count(p => p.Events.Values.Any(e => e.Pack == reference)));
    }

    /// <summary>Removes the file; whatever used it goes back to the default sound.</summary>
    public static void DeleteSound(CustomSound sound)
    {
        var reference = Ref(sound);
        foreach (var kind in Enum.GetValues<SoundKind>())
            if (Choice(kind).Pack == reference) Choice(kind).Pack = Packs[0].Id;
        foreach (var entry in S.Packs.SelectMany(p => p.Events.Values))
            if (entry.Pack == reference) entry.Pack = Packs[0].Id;
        S.Library.Remove(sound);
        if (PathOf(sound) is not { } path) return;
        Clips.TryRemove(path, out _);
        try { File.Delete(path); }
        catch (Exception ex) { Log.Warn($"Deleting {path} failed: {ex.Message}"); }
    }

    /// <summary>Moves the one-upload-per-event files of earlier versions into the library.</summary>
    public static void Migrate()
    {
        foreach (var choice in S.Events.Values.Where(c => c != null))
        {
            var selected = choice.Pack == "custom";
            if (choice.CustomFile is { Length: > 0 } file && File.Exists(Path.Combine(CustomDir, Path.GetFileName(file))))
            {
                var sound = new CustomSound
                {
                    Id = Guid.NewGuid().ToString("N")[..12], File = Path.GetFileName(file), Name = choice.CustomName ?? Path.GetFileName(file),
                };
                S.Library.Add(sound);
                if (selected) choice.Pack = Ref(sound);
            }
            else if (selected) choice.Pack = Packs[0].Id;
            choice.CustomFile = choice.CustomName = null;
        }
        // Earlier versions had one set of volumes: it stays with the pack that was in use.
        var current = Choice(SoundKind.Click).Pack;
        S.BuiltInId ??= Packs.Any(p => p.Id == current) ? current : Packs[0].Id;
    }

    // ---------- packs ----------

    public static IReadOnlyList<UserSoundPack> UserPacks => S.Packs;

    public static UserSoundPack? ActivePack => S.Packs.FirstOrDefault(p => p.Id == S.ActivePackId);

    public static string UniquePackName(string name)
    {
        var n = name.Trim();
        bool Taken(string candidate) => S.Packs.Any(p => p.Name.Equals(candidate, StringComparison.OrdinalIgnoreCase));
        if (!Taken(n)) return n;
        var i = 2;
        while (Taken($"{n} ({i})")) i++;
        return $"{n} ({i})";
    }

    /// <summary>The current sound and volume of every event.</summary>
    private static Dictionary<string, PackSound> Snapshot() =>
        Enum.GetValues<SoundKind>().ToDictionary(Key, k => new PackSound { Pack = Valid(Choice(k).Pack), Volume = Choice(k).Volume });

    /// <summary>The built-in pack whose volumes apply while no user pack is selected.</summary>
    public static string BuiltInId => Packs.Any(p => p.Id == S.BuiltInId) ? S.BuiltInId! : Packs[0].Id;

    /// <summary>A new pack from what the events use now, which becomes the active one.</summary>
    public static UserSoundPack CreatePack(string name)
    {
        SyncActivePack();
        var pack = new UserSoundPack { Id = Guid.NewGuid().ToString("N")[..12], Name = UniquePackName(name), Events = Snapshot() };
        S.Packs.Add(pack);
        S.ActivePackId = pack.Id;
        return pack;
    }

    public static void RenamePack(UserSoundPack pack, string name)
    {
        if (!pack.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)) pack.Name = UniquePackName(name);
        else pack.Name = name.Trim();
    }

    /// <summary>Removes the pack only: the events keep their sounds and the files stay in the library.</summary>
    public static void DeletePack(UserSoundPack pack)
    {
        S.Packs.Remove(pack);
        if (S.ActivePackId != pack.Id) return;
        S.ActivePackId = null;
        // The pack's volumes go with it.
        RestoreBuiltInVolumes();
    }

    private static void RestoreBuiltInVolumes()
    {
        var volumes = S.BuiltInVolumes.GetValueOrDefault(BuiltInId);
        foreach (var kind in Enum.GetValues<SoundKind>())
            Choice(kind).Volume = Math.Clamp(volumes != null && volumes.TryGetValue(Key(kind), out var v) ? v : 100, 0, 100);
    }

    public static void UsePack(UserSoundPack pack)
    {
        SyncActivePack(); // what is being left keeps its volumes
        S.ActivePackId = pack.Id;
        foreach (var kind in Enum.GetValues<SoundKind>())
        {
            if (!pack.Events.TryGetValue(Key(kind), out var entry)) continue;
            Choice(kind).Pack = Valid(entry.Pack);
            Choice(kind).Volume = Math.Clamp(entry.Volume, 0, 100);
        }
    }

    /// <summary>Gives every event the sound of a built-in pack, at the volumes last set for it. No user pack is changed by that.</summary>
    public static void UseBuiltIn(string id)
    {
        SyncActivePack();
        S.ActivePackId = null;
        S.BuiltInId = id;
        foreach (var kind in Enum.GetValues<SoundKind>()) Choice(kind).Pack = id;
        RestoreBuiltInVolumes();
    }

    /// <summary>Records the events' current sounds and volumes in the active user pack, or else the volumes for the built-in one.</summary>
    public static void SyncActivePack()
    {
        if (ActivePack is { } pack) pack.Events = Snapshot();
        else S.BuiltInVolumes[BuiltInId] = Enum.GetValues<SoundKind>().ToDictionary(Key, k => Choice(k).Volume);
    }
}
