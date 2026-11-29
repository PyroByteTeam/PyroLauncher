using System.IO.Compression;
using System.Text.Json;
using PyroLauncher.Core;

namespace PyroLauncher.UI;

/// <summary>A sound pack file that was read and checked. Holds the unpacked sounds until it is added or dropped.</summary>
public sealed class ImportedSounds : IDisposable
{
    internal record Item(SoundKind Kind, string Pack, int Volume, string? File, string? FileName);

    internal string TempDir { get; } = Directory.CreateTempSubdirectory("pyrosounds-").FullName;
    internal List<Item> Items { get; } = [];
    /// <summary>The pack's name, when the file has one.</summary>
    public string? Name { get; internal set; }

    public void Dispose()
    {
        try { Directory.Delete(TempDir, true); }
        catch (Exception ex) { Log.Warn($"Deleting {TempDir} failed: {ex.Message}"); }
    }
}

/// <summary>Sharing a pack as one file: a zip with sounds.json and the custom sounds the pack uses.</summary>
public static partial class SoundService
{
    public const string PackExtension = ".pyrosounds";
    private const string PackJson = "sounds.json";

    private class PackFile
    {
        public int Format { get; set; } = 2;
        public string? Name { get; set; }
        public Dictionary<string, PackEntry>? Events { get; set; }
    }

    private class PackEntry
    {
        /// <summary>Id of a built-in pack, or "custom" when <see cref="File"/> holds the sound.</summary>
        public string? Pack { get; set; }
        public int Volume { get; set; } = 100;
        public string? File { get; set; }
        public string? Name { get; set; }
    }

    /// <summary>Writes a user pack, or what the events use now when <paramref name="source"/> is null.</summary>
    public static void ExportPack(UserSoundPack? source, string name, string destination)
    {
        var events = source?.Events ?? Snapshot();
        var tmp = destination + ".tmp";
        File.Delete(tmp);
        try
        {
            using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
            {
                var pack = new PackFile { Name = source?.Name ?? name, Events = [] };
                // A sound used by several events is stored once.
                var stored = new Dictionary<string, string>();
                foreach (var (key, value) in events)
                {
                    var entry = pack.Events[key] = new PackEntry { Pack = Valid(value.Pack), Volume = value.Volume };
                    if (Find(value.Pack) is not { } sound) continue;
                    if (PathOf(sound) is not { } path) { entry.Pack = Packs[0].Id; continue; }
                    if (!stored.TryGetValue(sound.Id, out var file))
                    {
                        file = stored[sound.Id] = sound.Id + Path.GetExtension(path).ToLowerInvariant();
                        zip.CreateEntryFromFile(path, file);
                    }
                    entry.Pack = "custom";
                    entry.File = file;
                    entry.Name = sound.Name;
                }
                using var json = zip.CreateEntry(PackJson).Open();
                JsonSerializer.Serialize(json, pack, JsonUtil.Options);
            }
            File.Move(tmp, destination, true);
        }
        catch
        {
            try { File.Delete(tmp); } catch { /* leftover */ }
            throw;
        }
    }

    /// <summary>Unpacks and checks a sound pack file. Nothing changes until <see cref="AddPack"/>.</summary>
    public static ImportedSounds ReadPack(string path)
    {
        var result = new ImportedSounds();
        try
        {
            using var zip = ZipFile.OpenRead(path);
            var json = zip.GetEntry(PackJson) ?? throw NotAPack();
            PackFile? pack;
            using (var s = json.Open()) pack = JsonSerializer.Deserialize<PackFile>(s, JsonUtil.Options);
            if (pack?.Events == null) throw NotAPack();
            result.Name = string.IsNullOrWhiteSpace(pack.Name) ? null : pack.Name.Trim()[..Math.Min(pack.Name.Trim().Length, 60)];

            foreach (var kind in Enum.GetValues<SoundKind>())
            {
                if (!pack.Events.TryGetValue(Key(kind), out var e) || e == null) continue;
                var volume = Math.Clamp(e.Volume, 0, 100);
                if (e.Pack != "custom")
                {
                    var id = Packs.Any(p => p.Id == e.Pack) ? e.Pack! : Packs[0].Id;
                    result.Items.Add(new(kind, id, volume, null, null));
                    continue;
                }

                var ext = Path.GetExtension(e.File ?? "").ToLowerInvariant();
                if (ext is not (".mp3" or ".ogg") || zip.GetEntry(e.File!) is not { } sound) throw NotAPack();
                // The file is named after the event, never after anything in the archive.
                var target = Path.Combine(result.TempDir, Key(kind) + ext);
                Extract(sound, target);
                using (var s = File.OpenRead(target)) AudioClip.Decode(s, ext); // throws when it can't be played
                result.Items.Add(new(kind, "custom", volume, target, Path.GetFileName(e.Name ?? e.File)));
            }
            if (result.Items.Count == 0) throw NotAPack();
            return result;
        }
        catch (Exception ex)
        {
            result.Dispose();
            if (ex is JsonException || ex is InvalidDataException && ex.Source == "System.IO.Compression") throw NotAPack();
            throw;
        }
    }

    private static InvalidDataException NotAPack() => new(L.T("This is not a sound pack file."));

    /// <summary>Unpacks one sound, stopping at the upload limit whatever size the archive claims.</summary>
    private static void Extract(ZipArchiveEntry entry, string target)
    {
        using var source = entry.Open();
        using var output = File.Create(target);
        var buffer = new byte[1 << 16];
        long total = 0;
        int n;
        while ((n = source.Read(buffer, 0, buffer.Length)) > 0)
        {
            if ((total += n) > MaxUploadBytes) throw new InvalidDataException(L.T("The sound file is too large (10 MB max)."));
            output.Write(buffer, 0, n);
        }
    }

    /// <summary>Adds the read file as a new user pack, with its sounds in the library, and starts using it.</summary>
    public static UserSoundPack AddPack(ImportedSounds sounds, string fallbackName)
    {
        var events = new Dictionary<string, PackSound>();
        foreach (var item in sounds.Items)
        {
            var reference = item.File != null ? Ref(AddSound(item.File, item.FileName)) : item.Pack;
            events[Key(item.Kind)] = new PackSound { Pack = reference, Volume = item.Volume };
        }
        var pack = new UserSoundPack
        {
            Id = Guid.NewGuid().ToString("N")[..12], Name = UniquePackName(sounds.Name ?? fallbackName), Events = events,
        };
        S.Packs.Add(pack);
        UsePack(pack);
        // Events the file didn't mention keep their sound, and the pack records it.
        SyncActivePack();
        return pack;
    }
}
