using System.IO;
using PyroLauncher.Core;
using PyroLauncher.Instances;
using PyroLauncher.UI;

namespace PyroLauncher.Content;

/// <summary>How a selected file gets to the target instance.</summary>
public enum TransferKind
{
    /// <summary>The file itself is copied over: it works on the target.</summary>
    AsIs,
    /// <summary>Not made for the target, and no other version has been found (yet).</summary>
    Unavailable,
    /// <summary>Another version of the same project is downloaded into the target.</summary>
    Replacement,
}

/// <summary>One selected file and what copying or moving it would do.</summary>
public class TransferItem(LocalItem item)
{
    public LocalItem Item { get; } = item;
    public TransferKind Kind { get; set; } = TransferKind.AsIs;
    /// <summary>The version to download (<see cref="TransferKind.Replacement"/>).</summary>
    public ProjectVersion? Version { get; set; }
    public string? Title { get; set; }
    public string? IconUrl { get; set; }
    /// <summary>The replacement is another project with the same name, so the user should check it's the same thing.</summary>
    public bool FoundByName { get; set; }
    /// <summary>Why nothing could be found.</summary>
    public string? Problem { get; set; }
    /// <summary>Files in the target that hold the same thing and would be replaced.</summary>
    public List<LocalItem> Existing { get; set; } = [];
}

/// <summary>Copies or moves mods / resource packs / shader packs from one instance or server pack to another.</summary>
public static class ContentTransfer
{
    /// <summary>Why files can't be taken out of or put into <paramref name="inst"/> right now, or null.</summary>
    public static string? BusyReason(Instance inst)
    {
        if (inst.IsServer)
        {
            var pack = Servers.ServerPackManager.Packs.FirstOrDefault(p => p.Instance == inst);
            return pack is { IsRunning: true } ? L.T("Server is running") : pack is { IsBusy: true } ? L.T("Busy") : null;
        }
        return inst.IsRunning ? L.T("Game is running") : inst.IsBusy ? L.T("Busy") : null;
    }

    /// <summary>Instances (and, for mods, server packs) other than <paramref name="source"/>.</summary>
    public static List<Instance> Targets(Instance source, ContentType type)
    {
        IEnumerable<Instance> all = InstanceManager.Instances;
        // Servers don't use resource packs or shaders.
        if (type == ContentType.Mod) all = all.Concat(Servers.ServerPackManager.Packs.Select(p => p.Instance));
        return all.Where(i => !StorageLocations.SamePath(i.GameDir, source.GameDir)).ToList();
    }

    /// <summary>True when the target runs the same game version (and loader, for mods), so every file fits as it is.</summary>
    public static bool SameSetup(Instance source, Instance target, ContentType type) =>
        source.Config.MinecraftVersion == target.Config.MinecraftVersion
        && (type != ContentType.Mod || source.Config.Loader == target.Config.Loader);

    /// <summary>
    /// Decides for every file whether it can be used as it is. When the setups differ, a file only counts as fitting if
    /// Modrinth or CurseForge list exactly that file for the target's game version (and loader).
    /// </summary>
    public static async Task<List<TransferItem>> CheckAsync(Instance source, ContentType type, IList<LocalItem> items, Instance target, CancellationToken ct)
    {
        var plan = items.Select(i => new TransferItem(i) { Title = i.Ref?.Title ?? i.Name, IconUrl = i.Ref?.IconUrl ?? i.IconUrl }).ToList();
        if (SameSetup(source, target, type)) return plan;

        await ContentService.IdentifyAsync(source, items, ct);
        var known = await PublishedVersionsAsync(items, ct);
        foreach (var t in plan)
        {
            t.Title = t.Item.Ref?.Title ?? t.Item.Name;
            t.IconUrl = t.Item.Ref?.IconUrl ?? t.Item.IconUrl;
            if (!known.TryGetValue(t.Item, out var v) || !Fits(v, type, source, target)) t.Kind = TransferKind.Unavailable;
        }
        return plan;
    }

    /// <summary>The online version that each local file is, matched by hash.</summary>
    private static async Task<Dictionary<LocalItem, ProjectVersion>> PublishedVersionsAsync(IList<LocalItem> items, CancellationToken ct)
    {
        var result = new Dictionary<LocalItem, ProjectVersion>();
        var files = items.Where(i => !i.IsDirectory).ToList();
        try
        {
            var hashes = await Task.Run(() => files.ToDictionary(i => i, i => { try { return Hashing.Sha1File(i.FilePath); } catch { return ""; } }), ct);
            var found = await ModrinthApi.IdentifyAsync(hashes.Values.Where(h => h.Length > 0), ct);
            foreach (var (item, hash) in hashes)
                if (found.TryGetValue(hash, out var v)) result[item] = v;
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.Warn($"Modrinth version lookup failed: {ex.Message}"); }

        var rest = files.Where(i => !result.ContainsKey(i)).ToList();
        if (rest.Count > 0 && CurseForgeApi.HasKey)
        {
            try
            {
                var prints = await Task.Run(() => rest.ToDictionary(i => i, i => Hashing.CurseForgeFingerprint(i.FilePath)), ct);
                var found = await CurseForgeApi.IdentifyAsync(prints.Values, ct);
                foreach (var (item, print) in prints)
                    if (found.TryGetValue(print, out var v)) result[item] = v;
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { Log.Warn($"CurseForge version lookup failed: {ex.Message}"); }
        }
        return result;
    }

    private static bool Fits(ProjectVersion v, ContentType type, Instance source, Instance target)
    {
        if (!v.GameVersions.Contains(target.Config.MinecraftVersion)) return false;
        if (type != ContentType.Mod) return true;
        // Some old CurseForge files carry no loader tag; trust them only between instances with the same loader.
        if (v.Loaders.Count == 0) return source.Config.Loader == target.Config.Loader;
        return v.Loaders.Contains(target.Config.Loader.LoaderSlug(), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Looks for a version of the same thing that fits the target: first in the project the file came from, then in projects
    /// with the same name on both sites (ports for another loader are often published separately).
    /// </summary>
    public static async Task FindAsync(TransferItem t, ContentType type, Instance target, CancellationToken ct)
    {
        var blocked = false;
        string? error = null;

        async Task<bool> TryProject(ContentSource source, string projectId, string? title, string? iconUrl, bool byName)
        {
            var versions = await ContentService.GetVersionsAsync(source, projectId, type, target, true, ct);
            // CurseForge ignores the game version filter for some files; never offer one that doesn't list it.
            versions = versions.Where(v => v.GameVersions.Contains(target.Config.MinecraftVersion)).ToList();
            if (versions.Count == 0) return false;
            var downloadable = versions.Where(v => !string.IsNullOrEmpty(v.Url)).ToList();
            var pick = downloadable.FirstOrDefault(v => v.ReleaseType == "release") ?? downloadable.FirstOrDefault();
            if (pick == null) { blocked = true; return false; }
            t.Kind = TransferKind.Replacement;
            t.Version = pick;
            t.FoundByName = byName;
            if (title != null) t.Title = title;
            if (iconUrl != null) t.IconUrl = iconUrl;
            return true;
        }

        async Task Attempt(Func<Task> search)
        {
            try { await search(); }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                Log.Warn($"Looking for {t.Item.Name} failed: {ex.Message}");
                error = ex.Message;
            }
        }

        var own = t.Item.Ref;
        if (own != null) await Attempt(async () => await TryProject(own.Source, own.ProjectId, null, null, false));

        var names = new[] { own?.Title, t.Item.Name }.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!).ToList();
        var keys = names.Select(MatchKey).Append(MatchKey(t.Item.ModId ?? "")).Where(k => k.Length > 1).ToHashSet();
        foreach (var site in new[] { ContentSource.Modrinth, ContentSource.CurseForge })
        {
            if (t.Kind == TransferKind.Replacement || names.Count == 0) break;
            if (site == ContentSource.CurseForge && !CurseForgeApi.HasKey) continue;
            await Attempt(async () =>
            {
                var query = CleanName(names[0]);
                var mc = target.Config.MinecraftVersion;
                var results = site == ContentSource.Modrinth
                    ? await ModrinthApi.SearchAsync(query, type, mc, target.Config.Loader, 0, ct)
                    : await CurseForgeApi.SearchAsync(query, type, mc, target.Config.Loader, 0, ct);
                foreach (var p in results.Where(p => keys.Contains(MatchKey(p.Title)) || keys.Contains(MatchKey(p.Slug))).Take(3))
                {
                    if (own != null && own.Source == p.Source && own.ProjectId == p.Id) continue;
                    if (await TryProject(p.Source, p.Id, p.Title, p.IconUrl, true)) return;
                }
            });
        }

        ct.ThrowIfCancellationRequested();
        if (t.Kind == TransferKind.Replacement) return;
        t.Problem = blocked ? L.T("The author only allows downloading it from the website.")
            : error != null ? L.F("Couldn't search: {0}", error)
            : L.F("No version for {0} was found.", SetupText(target, type));
    }

    /// <summary>"Sodium (Fabric)" → "Sodium": loader tags in names get in the way of matching.</summary>
    private static string CleanName(string name) =>
        System.Text.RegularExpressions.Regex.Replace(name, @"\s*[\(\[][^\)\]]*[\)\]]", "").Trim() is { Length: > 0 } s ? s : name;

    private static string MatchKey(string name) => new(CleanName(name).Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    /// <summary>"1.20.1 Forge" for mods, "1.20.1" for packs.</summary>
    public static string SetupText(Instance inst, ContentType type) =>
        type == ContentType.Mod ? $"{inst.Config.MinecraftVersion} {inst.LoaderText}" : inst.Config.MinecraftVersion;

    /// <summary>Fills in <see cref="TransferItem.Existing"/>: what the target already has of each thing.</summary>
    public static async Task FindExistingAsync(IList<TransferItem> plan, ContentType type, Instance target, CancellationToken ct)
    {
        var there = await Task.Run(() => LocalContentScanner.Scan(target, type), ct);
        foreach (var t in plan) t.Existing = Matches(there, t);
    }

    private static List<LocalItem> Matches(List<LocalItem> there, TransferItem t)
    {
        var source = t.Version?.Source ?? t.Item.Ref?.Source;
        var project = t.Version?.ProjectId ?? t.Item.Ref?.ProjectId;
        var fileName = t.Version?.FileName ?? t.Item.BaseName;
        return there.Where(x =>
            x.BaseName.Equals(fileName, StringComparison.OrdinalIgnoreCase)
            || (project != null && x.Ref != null && x.Ref.Source == source && x.Ref.ProjectId == project)
            || (t.Item.Type == ContentType.Mod && !string.IsNullOrEmpty(t.Item.ModId) && x.ModId == t.Item.ModId)).ToList();
    }

    /// <summary>
    /// Puts one file into the target, replacing what it already has of the same thing. With <paramref name="removeOriginal"/>
    /// it's a move: the original is removed, but only once the target has its copy. Must be called on the UI thread.
    /// </summary>
    public static async Task TransferAsync(Instance source, ContentType type, TransferItem t, Instance target, bool removeOriginal, CancellationToken ct)
    {
        if (BusyReason(source) is { } a) throw new InvalidOperationException(a);
        if (BusyReason(target) is { } b) throw new InvalidOperationException(b);
        var item = t.Item;
        if (item.IsDirectory ? !Directory.Exists(item.FilePath) : !File.Exists(item.FilePath))
            throw new FileNotFoundException(L.T("The file is no longer there."));

        if (t.Kind == TransferKind.AsIs) await CopyAsync(source, type, t, target, ct);
        else if (t.Kind == TransferKind.Replacement) await DownloadAsync(type, t, target, ct);
        else throw new InvalidOperationException(t.Problem ?? L.T("Nothing to copy."));

        var settings = item.FilePath + ".txt";
        if (removeOriginal)
        {
            // A pack that is switched on has to leave the source's game options too.
            if (type != ContentType.Mod && item.IsEnabled) item.IsEnabled = false;
            try { ContentService.Delete(source, item); }
            catch (Exception ex) { throw new IOException(L.F("It's in the target now, but the original couldn't be removed: {0}", ex.Message), ex); }
        }
        // Shader settings live next to the pack and only make sense for the same file.
        if (type == ContentType.ShaderPack && t.Kind == TransferKind.AsIs && File.Exists(settings))
        {
            try
            {
                var dest = Path.Combine(target.GameDir, type.Folder(), Path.GetFileName(settings));
                if (removeOriginal) File.Move(settings, dest, true);
                else File.Copy(settings, dest, true);
            }
            catch (Exception ex) { Log.Warn($"Could not transfer shader settings: {ex.Message}"); }
        }
    }

    private static async Task CopyAsync(Instance source, ContentType type, TransferItem t, Instance target, CancellationToken ct)
    {
        var item = t.Item;
        var folder = Path.Combine(target.GameDir, type.Folder());
        var dest = Path.Combine(folder, item.FileName);
        var temp = dest + ".part";
        var from = item.FilePath;
        var isDirectory = item.IsDirectory;

        // Copy under a temporary name first, so a failed copy leaves the target as it was.
        await Task.Run(() =>
        {
            Directory.CreateDirectory(folder);
            try
            {
                if (isDirectory) CopyDirectory(from, temp, ct);
                else File.Copy(from, temp, true);
                ct.ThrowIfCancellationRequested();
            }
            catch
            {
                try { if (isDirectory) Directory.Delete(temp, true); else File.Delete(temp); } catch { }
                throw;
            }
        }, CancellationToken.None);

        foreach (var old in t.Existing)
            if (old.IsDirectory ? Directory.Exists(old.FilePath) : File.Exists(old.FilePath))
                ContentService.Delete(target, old);
        if (isDirectory) Directory.Move(temp, dest);
        else File.Move(temp, dest, true);

        var known = ContentIndex.Load(source).Files.GetValueOrDefault(item.IndexKey) ?? item.Ref;
        ContentIndex.Update(target, idx =>
        {
            if (known != null) idx.Files[item.IndexKey] = known;
            else idx.Files.Remove(item.IndexKey);
            idx.Touch(item.IndexKey);
        });
    }

    private static void CopyDirectory(string from, string to, CancellationToken ct)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from))
        {
            ct.ThrowIfCancellationRequested();
            File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
        }
        foreach (var d in Directory.GetDirectories(from)) CopyDirectory(d, Path.Combine(to, Path.GetFileName(d)), ct);
    }

    private static async Task DownloadAsync(ContentType type, TransferItem t, Instance target, CancellationToken ct)
    {
        var version = t.Version!;
        // Look again: an earlier item may have brought this one in as a dependency.
        var there = await Task.Run(() => LocalContentScanner.Scan(target, type), ct);
        var existing = Matches(there, t);

        var dest = await ContentService.InstallAsync(target, type, version, t.Title, t.IconUrl, existing.FirstOrDefault(), null, ct);

        // Keep the on / off state the mod had in the source.
        if (type == ContentType.Mod)
        {
            var off = dest + LocalItem.DisabledSuffix;
            if (!t.Item.IsEnabled && File.Exists(dest)) File.Move(dest, off, true);
            else if (t.Item.IsEnabled && !File.Exists(dest) && File.Exists(off)) File.Move(off, dest);
        }

        foreach (var old in existing.Skip(1))
        {
            if (old.BaseName.Equals(version.FileName, StringComparison.OrdinalIgnoreCase)) continue;
            if (old.IsDirectory ? Directory.Exists(old.FilePath) : File.Exists(old.FilePath))
                ContentService.Delete(target, old);
        }
    }
}
