using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using PyroLauncher.Content;
using PyroLauncher.Core;
using PyroLauncher.UI;

namespace PyroLauncher.Instances;

/// <summary>The parts of a modpack that versions track.</summary>
public enum TrackedArea { Mods, ResourcePacks, Shaders, Configs }

public enum ChangeKind { Added, Removed, Updated, Changed, Enabled, Disabled }

/// <summary>One file in a saved version. Files that can be downloaded again from Modrinth / CurseForge keep only their
/// <see cref="Url"/>; every other file is copied into the history folder, stored once per content hash.</summary>
public class TrackedFile
{
    public string Sha1 { get; set; } = "";
    public long Size { get; set; }
    /// <summary>Display name of a mod / pack (from Modrinth / CurseForge or the file's own metadata).</summary>
    public string? Name { get; set; }
    public string? Version { get; set; }
    public ContentSource? Source { get; set; }
    public string? ProjectId { get; set; }
    public string? VersionId { get; set; }
    public string? IconUrl { get; set; }
    public DateTime? VersionDate { get; set; }
    /// <summary>Where the exact file can be downloaded again; null when the file itself is stored.</summary>
    public string? Url { get; set; }
}

public class VersionChange
{
    public TrackedArea Area { get; set; }
    public ChangeKind Kind { get; set; }
    public string Name { get; set; } = "";
    public string? From { get; set; }
    public string? To { get; set; }
}

/// <summary>A saved state of the modpack, as listed in the history index.</summary>
public class ModpackVersion
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public DateTime Created { get; set; }
    /// <summary>Saved automatically before a restore, so unsaved changes aren't lost.</summary>
    public bool IsTemp { get; set; }
    public string? ParentId { get; set; }
    /// <summary>Kept so the change list still says what it was compared with after that version is deleted.</summary>
    public string? ParentName { get; set; }
    public int FileCount { get; set; }
    public int LinkedCount { get; set; }
    /// <summary>Bytes of file copies this version added to the history folder.</summary>
    public long StoredBytes { get; set; }
    /// <summary>Differences from <see cref="ParentId"/> (from nothing for the first version).</summary>
    public List<VersionChange> Changes { get; set; } = [];
}

public class VersionHistory
{
    /// <summary>The version the instance's files were last saved as or restored to.</summary>
    public string? Head { get; set; }
    public List<ModpackVersion> Versions { get; set; } = [];
}

/// <summary>A restore stopped while files were being replaced, so the game folder is a mix of both versions.</summary>
public class RestoreIncompleteException(string message, Exception inner) : IOException(message, inner);

/// <summary>Result of a restore: the version saved from unsaved changes first, if there were any.</summary>
public record RestoreResult(ModpackVersion? Temp);

/// <summary>
/// Version control for an instance's mods, resource packs, shaders and configs. Data lives in &lt;instance&gt;/history:
/// index.json (list + head), versions/&lt;id&gt;.json (every tracked file with its hash) and files/ (stored copies by SHA-1,
/// so a file is only kept once however many versions contain it).
/// </summary>
public static class ModpackVersions
{
    public static readonly string[] ContentRoots = ["mods", "resourcepacks", "shaderpacks"];
    public static readonly string[] ConfigRoots = ["config", "defaultconfigs"];
    private static IEnumerable<string> Roots => ContentRoots.Concat(ConfigRoots);

    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Gates = new(StringComparer.OrdinalIgnoreCase);
    private static SemaphoreSlim Gate(Instance inst) => Gates.GetOrAdd(inst.Dir, _ => new SemaphoreSlim(1, 1));

    /// <summary>Raised (on any thread) after the version list of an instance changed.</summary>
    public static event Action<Instance>? Changed;

    public static string Root(Instance inst) => Path.Combine(inst.Dir, "history");
    private static string IndexPath(Instance inst) => Path.Combine(Root(inst), "index.json");
    private static string ManifestPath(Instance inst, string id) => Path.Combine(Root(inst), "versions", id + ".json");
    private static string BlobPath(Instance inst, string sha1) => Path.Combine(Root(inst), "files", sha1[..2], sha1);
    private static string HashCachePath(Instance inst) => Path.Combine(Root(inst), "hashes.json");
    private static string StagingDir(Instance inst) => Path.Combine(Root(inst), "restore");

    private static Dictionary<string, TrackedFile> NewFileMap() => new(StringComparer.OrdinalIgnoreCase);

    public static VersionHistory Load(Instance inst)
    {
        var h = JsonUtil.Load<VersionHistory>(IndexPath(inst)) ?? new VersionHistory();
        h.Versions ??= [];
        return h;
    }

    private static void Save(Instance inst, VersionHistory h) => JsonUtil.Save(IndexPath(inst), h);

    private static Dictionary<string, TrackedFile>? LoadManifest(Instance inst, string id)
    {
        var m = JsonUtil.Load<Dictionary<string, TrackedFile>>(ManifestPath(inst, id));
        return m == null ? null : new Dictionary<string, TrackedFile>(m, StringComparer.OrdinalIgnoreCase);
    }

    public static long StorageSize(Instance inst) => StorageUsage.DirSize(Root(inst));

    /// <summary>Removes every saved version and stored file of the instance.</summary>
    public static async Task DeleteAllAsync(Instance inst)
    {
        var gate = Gate(inst);
        await gate.WaitAsync();
        try { await Task.Run(() => { if (Directory.Exists(Root(inst))) Directory.Delete(Root(inst), true); }); }
        finally { gate.Release(); }
        Changed?.Invoke(inst);
    }

    /// <summary>Display names of the instance's current mods and packs, keyed by path relative to the game folder.
    /// Call on the UI thread: it reads the live content lists.</summary>
    public static Dictionary<string, (string Name, string Version)> CollectNames(Instance inst)
    {
        var names = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);
        foreach (var type in new[] { ContentType.Mod, ContentType.ResourcePack, ContentType.ShaderPack })
        {
            foreach (var item in ContentStore.Get(inst, type).Items)
            {
                if (item.IsDirectory) continue;
                names[Rel(inst, item.FilePath)] = (item.Name, item.Version);
            }
        }
        return names;
    }

    private static string Rel(Instance inst, string path) => Path.GetRelativePath(inst.GameDir, path).Replace('\\', '/');
    private static string Full(Instance inst, string rel) => Path.Combine(inst.GameDir, rel.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>True for a file directly inside mods/, resourcepacks/ or shaderpacks/ (folder and name without ".disabled").</summary>
    private static bool IsContentFile(string rel, out string folder, out string baseName)
    {
        folder = baseName = "";
        var parts = rel.Split('/');
        if (parts.Length != 2 || !ContentRoots.Contains(parts[0], StringComparer.OrdinalIgnoreCase)) return false;
        folder = parts[0].ToLowerInvariant();
        baseName = parts[1].EndsWith(LocalItem.DisabledSuffix, StringComparison.OrdinalIgnoreCase) ? parts[1][..^LocalItem.DisabledSuffix.Length] : parts[1];
        return true;
    }

    private static TrackedArea AreaOf(string root) => root.ToLowerInvariant() switch
    {
        "mods" => TrackedArea.Mods,
        "resourcepacks" => TrackedArea.ResourcePacks,
        "shaderpacks" => TrackedArea.Shaders,
        _ => TrackedArea.Configs,
    };

    private class HashEntry
    {
        public long Size { get; set; }
        public long Ticks { get; set; }
        public string Sha1 { get; set; } = "";
    }

    /// <summary>Hashes every tracked file in the game folder (unchanged files reuse the cached hash) and attaches what the
    /// content index knows about where mods and packs came from.</summary>
    private static Dictionary<string, TrackedFile> Scan(Instance inst, IReadOnlyDictionary<string, (string Name, string Version)>? names,
        IProgress<TaskProgress>? progress, CancellationToken ct)
    {
        var cache = JsonUtil.Load<Dictionary<string, HashEntry>>(HashCachePath(inst)) ?? [];
        cache = new Dictionary<string, HashEntry>(cache, StringComparer.OrdinalIgnoreCase);
        var fresh = new Dictionary<string, HashEntry>(StringComparer.OrdinalIgnoreCase);
        var index = ContentIndex.Load(inst);
        var files = NewFileMap();
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };

        var paths = new List<string>();
        foreach (var root in Roots)
        {
            var dir = Path.Combine(inst.GameDir, root);
            if (!Directory.Exists(dir)) continue;
            foreach (var file in Directory.EnumerateFiles(dir, "*", options))
            {
                var n = Path.GetFileName(file);
                if (n.EndsWith(".part", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) continue;
                paths.Add(file);
            }
        }

        for (int i = 0; i < paths.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var file = paths[i];
            var rel = Rel(inst, file);
            var fi = new FileInfo(file);
            string sha1;
            if (cache.TryGetValue(rel, out var c) && c.Size == fi.Length && c.Ticks == fi.LastWriteTimeUtc.Ticks) sha1 = c.Sha1;
            else
            {
                if (i % 10 == 0) progress?.Report(new TaskProgress(L.F("Reading files… ({0}/{1})", i, paths.Count), (double)i / paths.Count));
                try { sha1 = Hashing.Sha1File(file); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    throw new IOException(L.F("Could not read {0}: {1}", rel, ex.Message), ex);
                }
            }
            fresh[rel] = new HashEntry { Size = fi.Length, Ticks = fi.LastWriteTimeUtc.Ticks, Sha1 = sha1 };

            var tf = new TrackedFile { Sha1 = sha1, Size = fi.Length };
            if (IsContentFile(rel, out var folder, out var baseName))
            {
                if (names != null && names.TryGetValue(rel, out var nm)) { tf.Name = nm.Name; tf.Version = string.IsNullOrEmpty(nm.Version) ? null : nm.Version; }
                if (index.Files.TryGetValue($"{folder}/{baseName}", out var r))
                {
                    tf.Source = r.Source;
                    tf.ProjectId = r.ProjectId;
                    tf.VersionId = r.VersionId;
                    tf.IconUrl = r.IconUrl;
                    tf.VersionDate = r.VersionDate;
                    if (r.Title != null) tf.Name = r.Title;
                    if (r.VersionNumber != null) tf.Version = r.VersionNumber;
                }
            }
            files[rel] = tf;
        }

        try { JsonUtil.Save(HashCachePath(inst), fresh); }
        catch (Exception ex) { Log.Warn($"Saving the hash cache failed: {ex.Message}"); }
        return files;
    }

    /// <summary>Finds download links for mods and packs that exist on Modrinth / CurseForge (exact file, checked by hash),
    /// reusing links already found for earlier versions. Files without a link are stored as copies.</summary>
    private static async Task ResolveDownloadsAsync(Instance inst, VersionHistory h, Dictionary<string, TrackedFile> files,
        IProgress<TaskProgress>? progress, CancellationToken ct)
    {
        var known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in h.Versions)
        {
            if (LoadManifest(inst, v.Id) is not { } m) continue;
            foreach (var f in m.Values) if (f.Url != null) known[f.Sha1] = f.Url;
        }

        var pending = new List<(string Rel, TrackedFile File)>();
        foreach (var (rel, f) in files)
        {
            if (!IsContentFile(rel, out _, out _)) continue;
            if (known.TryGetValue(f.Sha1, out var url)) f.Url = url;
            else pending.Add((rel, f));
        }
        if (pending.Count == 0) return;

        progress?.Report(new TaskProgress(L.T("Looking up files on Modrinth and CurseForge…")));
        try
        {
            var found = await ModrinthApi.IdentifyAsync(pending.Select(p => p.File.Sha1).Distinct(), ct);
            foreach (var (_, f) in pending)
            {
                if (found.TryGetValue(f.Sha1, out var v) && !string.IsNullOrEmpty(v.Url) && string.Equals(v.Sha1, f.Sha1, StringComparison.OrdinalIgnoreCase))
                    f.Url = v.Url;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.Warn($"Modrinth lookup for versions failed: {ex.Message}"); }

        var rest = pending.Where(p => p.File.Url == null).ToList();
        if (rest.Count == 0 || !CurseForgeApi.HasKey) return;
        try
        {
            var prints = await Task.Run(() => rest.ToDictionary(p => p.File, p => Hashing.CurseForgeFingerprint(Full(inst, p.Rel))), ct);
            var found = await CurseForgeApi.IdentifyAsync(prints.Values.Distinct(), ct);
            foreach (var (f, fp) in prints)
            {
                if (!found.TryGetValue(fp, out var v) || string.IsNullOrEmpty(v.Url)) continue;
                if (v.Sha1 != null && !string.Equals(v.Sha1, f.Sha1, StringComparison.OrdinalIgnoreCase)) continue;
                f.Url = v.Url;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.Warn($"CurseForge lookup for versions failed: {ex.Message}"); }
    }

    /// <summary>Saves the current files as a new version that follows the current head.</summary>
    public static async Task<ModpackVersion> CreateAsync(Instance inst, string name, IReadOnlyDictionary<string, (string Name, string Version)>? names,
        IProgress<TaskProgress>? progress, CancellationToken ct)
    {
        var gate = Gate(inst);
        await gate.WaitAsync(ct);
        try
        {
            var h = Load(inst);
            progress?.Report(new TaskProgress(L.T("Reading files…")));
            var files = await Task.Run(() => Scan(inst, names, progress, ct), ct);
            var v = await CreateCoreAsync(inst, h, files, name, false, progress, ct);
            return v;
        }
        finally
        {
            gate.Release();
            Changed?.Invoke(inst);
        }
    }

    private static async Task<ModpackVersion> CreateCoreAsync(Instance inst, VersionHistory h, Dictionary<string, TrackedFile> files, string name, bool temp,
        IProgress<TaskProgress>? progress, CancellationToken ct)
    {
        await ResolveDownloadsAsync(inst, h, files, progress, ct);

        var parent = h.Head != null ? h.Versions.FirstOrDefault(v => v.Id == h.Head) : null;
        var parentFiles = parent != null ? LoadManifest(inst, parent.Id) ?? NewFileMap() : NewFileMap();

        progress?.Report(new TaskProgress(L.T("Saving files…")));
        long added = await Task.Run(() =>
        {
            long bytes = 0;
            foreach (var (rel, f) in files)
            {
                if (f.Url != null) continue;
                ct.ThrowIfCancellationRequested();
                var blob = BlobPath(inst, f.Sha1);
                if (File.Exists(blob)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(blob)!);
                var tmp = blob + ".tmp";
                File.Copy(Full(inst, rel), tmp, true);
                File.Move(tmp, blob, true);
                bytes += f.Size;
            }
            return bytes;
        }, ct);

        var version = new ModpackVersion
        {
            Id = $"{DateTime.Now:yyyyMMdd-HHmmss}-{RandomNumberGenerator.GetHexString(4, true)}",
            Name = name,
            Created = DateTime.Now,
            IsTemp = temp,
            ParentId = parent?.Id,
            ParentName = parent?.Name,
            FileCount = files.Count,
            LinkedCount = files.Values.Count(f => f.Url != null),
            StoredBytes = added,
            Changes = Compare(parentFiles, files),
        };
        JsonUtil.Save(ManifestPath(inst, version.Id), files);
        h.Versions.Add(version);
        h.Head = version.Id;
        Save(inst, h);
        return version;
    }

    /// <summary>What changed in the game folder since the head version (everything counts as added when there is none).</summary>
    public static async Task<List<VersionChange>> PendingChangesAsync(Instance inst, IReadOnlyDictionary<string, (string Name, string Version)>? names, CancellationToken ct)
    {
        var gate = Gate(inst);
        await gate.WaitAsync(ct);
        try
        {
            var h = Load(inst);
            var current = await Task.Run(() => Scan(inst, names, null, ct), ct);
            var head = h.Head != null ? LoadManifest(inst, h.Head) : null;
            return Compare(head ?? NewFileMap(), current);
        }
        finally { gate.Release(); }
    }

    /// <summary>Differences between two versions; a null id stands for the files in the game folder right now.</summary>
    public static async Task<List<VersionChange>> CompareAsync(Instance inst, string? fromId, string? toId,
        IReadOnlyDictionary<string, (string Name, string Version)>? names, CancellationToken ct)
    {
        var gate = Gate(inst);
        await gate.WaitAsync(ct);
        try
        {
            Dictionary<string, TrackedFile>? current = null;
            Dictionary<string, TrackedFile> Get(string? id)
            {
                if (id == null) return current ??= Scan(inst, names, null, ct);
                return LoadManifest(inst, id) ?? throw new IOException(L.T("This version's file list is missing."));
            }
            return await Task.Run(() => Compare(Get(fromId), Get(toId)), ct);
        }
        finally { gate.Release(); }
    }

    /// <summary>Deletes a version and every stored file no other version needs.</summary>
    public static async Task DeleteAsync(Instance inst, string id)
    {
        var gate = Gate(inst);
        await gate.WaitAsync();
        try
        {
            await Task.Run(() =>
            {
                var h = Load(inst);
                h.Versions.RemoveAll(v => v.Id == id);
                try { File.Delete(ManifestPath(inst, id)); } catch (Exception ex) { Log.Warn($"Deleting version {id} failed: {ex.Message}"); }
                if (h.Head == id) h.Head = h.Versions.OrderByDescending(v => v.Created).FirstOrDefault()?.Id;
                Save(inst, h);
                CollectGarbage(inst, h);
            });
        }
        finally
        {
            gate.Release();
            Changed?.Invoke(inst);
        }
    }

    public static async Task RenameAsync(Instance inst, string id, string name)
    {
        var gate = Gate(inst);
        await gate.WaitAsync();
        try
        {
            var h = Load(inst);
            if (h.Versions.FirstOrDefault(v => v.Id == id) is not { } version) return;
            version.Name = name;
            version.IsTemp = false;
            foreach (var child in h.Versions.Where(v => v.ParentId == id)) child.ParentName = name;
            Save(inst, h);
        }
        finally
        {
            gate.Release();
            Changed?.Invoke(inst);
        }
    }

    private static void CollectGarbage(Instance inst, VersionHistory h)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in h.Versions)
            if (LoadManifest(inst, v.Id) is { } m)
                foreach (var f in m.Values) used.Add(f.Sha1);

        var dir = Path.Combine(Root(inst), "files");
        if (!Directory.Exists(dir)) return;
        foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).ToList())
        {
            if (used.Contains(Path.GetFileName(file))) continue;
            try { File.Delete(file); } catch (Exception ex) { Log.Warn($"Removing stored file failed: {ex.Message}"); }
        }
        foreach (var sub in Directory.GetDirectories(dir))
            try { if (!Directory.EnumerateFileSystemEntries(sub).Any()) Directory.Delete(sub); } catch { }
    }

    private static bool SameFiles(Dictionary<string, TrackedFile> a, Dictionary<string, TrackedFile> b) =>
        a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var o) && string.Equals(o.Sha1, kv.Value.Sha1, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Makes the game folder match a saved version. Unsaved changes are saved first as a temporary version. Every file the
    /// version needs is gathered (from stored copies, the game folder or a download) before anything is changed, so a failed
    /// download leaves the instance as it was.
    /// </summary>
    public static async Task<RestoreResult> RestoreAsync(Instance inst, string id, IReadOnlyDictionary<string, (string Name, string Version)>? names,
        IProgress<TaskProgress>? progress, CancellationToken ct)
    {
        var gate = Gate(inst);
        await gate.WaitAsync(ct);
        try
        {
            var h = Load(inst);
            var target = h.Versions.FirstOrDefault(v => v.Id == id) ?? throw new IOException(L.T("This version no longer exists."));
            var wanted = LoadManifest(inst, id) ?? throw new IOException(L.T("This version's file list is missing."));

            progress?.Report(new TaskProgress(L.T("Reading files…")));
            var current = await Task.Run(() => Scan(inst, names, progress, ct), ct);
            var head = h.Head != null ? LoadManifest(inst, h.Head) : null;

            ModpackVersion? temp = null;
            if ((head == null || !SameFiles(head, current)) && !SameFiles(current, wanted))
            {
                progress?.Report(new TaskProgress(L.T("Saving the current state…")));
                temp = await CreateCoreAsync(inst, h, current, L.F("Before restoring \"{0}\"", target.Name), true, progress, ct);
            }

            var remove = current.Keys.Where(k => !wanted.ContainsKey(k)).ToList();
            var write = wanted.Where(kv => !current.TryGetValue(kv.Key, out var c) || !string.Equals(c.Sha1, kv.Value.Sha1, StringComparison.OrdinalIgnoreCase)).ToList();

            var staging = StagingDir(inst);
            await Task.Run(() =>
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, true);
                Directory.CreateDirectory(staging);
            }, ct);

            progress?.Report(new TaskProgress(L.T("Gathering files…")));
            var local = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (rel, f) in current) local.TryAdd(f.Sha1, Full(inst, rel));
            var downloads = new List<DownloadItem>();
            await Task.Run(() =>
            {
                foreach (var (rel, f) in write.DistinctBy(kv => kv.Value.Sha1.ToLowerInvariant()))
                {
                    ct.ThrowIfCancellationRequested();
                    var staged = Path.Combine(staging, f.Sha1);
                    var blob = BlobPath(inst, f.Sha1);
                    if (File.Exists(blob)) File.Copy(blob, staged, true);
                    else if (local.TryGetValue(f.Sha1, out var have)) File.Copy(have, staged, true);
                    else if (f.Url != null) downloads.Add(new DownloadItem(f.Url, staged, f.Sha1));
                    else throw new IOException(L.F("{0} is missing from the saved files.", rel));
                }
            }, ct);

            if (downloads.Count > 0)
            {
                using var job = DownloadManager.Begin(L.F("Restoring {0}", inst.Name));
                try { await Downloader.DownloadAllAsync(downloads, progress, L.T("mods and packs"), ct); }
                catch { job.Fail(); throw; }
            }

            progress?.Report(new TaskProgress(L.T("Applying the version…")));
            try
            {
                await Task.Run(() =>
                {
                    foreach (var rel in remove)
                    {
                        var full = Full(inst, rel);
                        if (!File.Exists(full)) continue;
                        Retry(() =>
                        {
                            File.SetAttributes(full, FileAttributes.Normal);
                            File.Delete(full);
                        });
                    }
                    foreach (var (rel, f) in write)
                    {
                        var full = Full(inst, rel);
                        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                        Retry(() =>
                        {
                            if (File.Exists(full)) File.SetAttributes(full, FileAttributes.Normal);
                            File.Copy(Path.Combine(staging, f.Sha1), full, true);
                        });
                    }
                    foreach (var root in Roots) RemoveEmptyFolders(Path.Combine(inst.GameDir, root), false);
                    try { Directory.Delete(staging, true); } catch (Exception ex) { Log.Warn($"Removing restore folder failed: {ex.Message}"); }
                }, CancellationToken.None);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new RestoreIncompleteException(L.F("Some files could not be replaced: {0} Close any program using the instance folder and restore again.", ex.Message), ex);
            }

            ContentIndex.Update(inst, idx =>
            {
                var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var (rel, f) in wanted)
                {
                    if (!IsContentFile(rel, out var folder, out var baseName)) continue;
                    var key = $"{folder}/{baseName}";
                    keep.Add(key);
                    if (f.ProjectId == null || f.Source == null) continue;
                    idx.Files[key] = new ContentRef
                    {
                        Source = f.Source.Value, ProjectId = f.ProjectId, VersionId = f.VersionId, Title = f.Name, IconUrl = f.IconUrl,
                        VersionNumber = f.Version, VersionDate = f.VersionDate,
                    };
                }
                foreach (var rel in current.Keys)
                    if (IsContentFile(rel, out var folder, out var baseName) && !keep.Contains($"{folder}/{baseName}"))
                        idx.Forget($"{folder}/{baseName}");
            });

            h.Head = target.Id;
            Save(inst, h);

            Ui.Run(() =>
            {
                foreach (var type in new[] { ContentType.Mod, ContentType.ResourcePack, ContentType.ShaderPack })
                    _ = ContentStore.Get(inst, type).RefreshAsync();
            });
            return new RestoreResult(temp);
        }
        finally
        {
            try { if (Directory.Exists(StagingDir(inst))) Directory.Delete(StagingDir(inst), true); } catch { }
            gate.Release();
            Changed?.Invoke(inst);
        }
    }

    /// <summary>Retries a file operation for a moment: the launcher's own folder scan or an antivirus can hold a file briefly.</summary>
    private static void Retry(Action action)
    {
        for (int attempt = 1; ; attempt++)
        {
            try { action(); return; }
            catch (IOException) when (attempt < 6) { Thread.Sleep(150 * attempt); }
            catch (UnauthorizedAccessException) when (attempt < 6) { Thread.Sleep(150 * attempt); }
        }
    }

    private static void RemoveEmptyFolders(string dir, bool removeSelf)
    {
        if (!Directory.Exists(dir)) return;
        foreach (var sub in Directory.GetDirectories(dir))
        {
            if (new DirectoryInfo(sub).Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
            RemoveEmptyFolders(sub, true);
        }
        if (removeSelf && !Directory.EnumerateFileSystemEntries(dir).Any())
            try { Directory.Delete(dir); } catch { }
    }

    // ---- Differences ----

    private record DiffItem(TrackedArea Area, string Name, string Version, bool Enabled, string Fingerprint);

    /// <summary>Groups files into what the user sees: one entry per mod / pack (folder packs as a whole) and per config file.
    /// Mods and packs from Modrinth / CurseForge are matched by project, so an update shows as one change.</summary>
    private static Dictionary<string, DiffItem> Items(Dictionary<string, TrackedFile> files)
    {
        var items = new Dictionary<string, DiffItem>(StringComparer.OrdinalIgnoreCase);
        var folders = new Dictionary<string, List<(string Sub, string Sha1)>>(StringComparer.OrdinalIgnoreCase);

        void Add(string key, DiffItem item)
        {
            var k = key;
            for (int n = 2; items.ContainsKey(k); n++) k = $"{key}#{n}";
            items[k] = item;
        }

        foreach (var (rel, f) in files.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
        {
            var parts = rel.Split('/');
            var area = AreaOf(parts[0]);
            if (area == TrackedArea.Configs)
            {
                Add("c|" + rel, new DiffItem(area, rel, "", true, f.Sha1));
                continue;
            }
            if (parts.Length > 2)
            {
                var key = $"{parts[0]}/{parts[1]}";
                if (!folders.TryGetValue(key, out var list)) folders[key] = list = [];
                list.Add((string.Join('/', parts.Skip(2)), f.Sha1));
                continue;
            }
            IsContentFile(rel, out var folder, out var baseName);
            var enabled = !parts[^1].EndsWith(LocalItem.DisabledSuffix, StringComparison.OrdinalIgnoreCase);
            var id = f.ProjectId != null ? $"{folder}|{f.Source}:{f.ProjectId}" : $"{folder}|{baseName}";
            var name = string.IsNullOrWhiteSpace(f.Name) ? Path.GetFileNameWithoutExtension(baseName) : f.Name!;
            Add(id, new DiffItem(area, name, f.Version ?? "", enabled, f.Sha1));
        }

        foreach (var (key, list) in folders)
        {
            var sb = new StringBuilder();
            foreach (var (rest, sha1) in list.OrderBy(x => x.Sub, StringComparer.OrdinalIgnoreCase)) sb.Append(rest).Append(':').Append(sha1).Append('\n');
            var print = Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
            var parts = key.Split('/');
            Add($"{parts[0].ToLowerInvariant()}|{parts[1]}/", new DiffItem(AreaOf(parts[0]), parts[1], "", true, print));
        }
        return items;
    }

    public static List<VersionChange> Compare(Dictionary<string, TrackedFile> from, Dictionary<string, TrackedFile> to)
    {
        var a = Items(from);
        var b = Items(to);
        var changes = new List<VersionChange>();
        foreach (var (key, n) in b)
        {
            if (!a.TryGetValue(key, out var o))
            {
                changes.Add(new VersionChange { Area = n.Area, Kind = ChangeKind.Added, Name = n.Name, To = Nz(n.Version) });
                continue;
            }
            if (o.Fingerprint != n.Fingerprint)
            {
                bool versioned = o.Version.Length > 0 && n.Version.Length > 0 && o.Version != n.Version;
                changes.Add(new VersionChange
                {
                    Area = n.Area, Kind = versioned ? ChangeKind.Updated : ChangeKind.Changed, Name = n.Name,
                    From = versioned ? o.Version : null, To = versioned ? n.Version : null,
                });
            }
            if (o.Enabled != n.Enabled)
                changes.Add(new VersionChange { Area = n.Area, Kind = n.Enabled ? ChangeKind.Enabled : ChangeKind.Disabled, Name = n.Name });
        }
        foreach (var (key, o) in a)
            if (!b.ContainsKey(key))
                changes.Add(new VersionChange { Area = o.Area, Kind = ChangeKind.Removed, Name = o.Name, From = Nz(o.Version) });

        return changes.OrderBy(c => c.Area).ThenBy(c => c.Kind).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string? Nz(string s) => s.Length == 0 ? null : s;

    public static string AreaTitle(TrackedArea a) => a switch
    {
        TrackedArea.Mods => L.T("Mods"),
        TrackedArea.ResourcePacks => L.T("Resource Packs"),
        TrackedArea.Shaders => L.T("Shaders"),
        _ => L.T("Configs"),
    };

    /// <summary>One line of the change list, e.g. "~ Sodium: 0.5.3 → 0.5.8".</summary>
    public static string Describe(VersionChange c) => c.Kind switch
    {
        ChangeKind.Added => c.To != null ? $"+ {c.Name} {c.To}" : $"+ {c.Name}",
        ChangeKind.Removed => c.From != null ? $"- {c.Name} {c.From}" : $"- {c.Name}",
        ChangeKind.Updated => $"~ {c.Name}: {c.From} → {c.To}",
        ChangeKind.Changed => L.F("~ {0} (changed)", c.Name),
        ChangeKind.Enabled => L.F("● {0} (enabled)", c.Name),
        _ => L.F("○ {0} (disabled)", c.Name),
    };

    /// <summary>The change list as plain text, grouped by area, for copying and the pop-out window.</summary>
    public static string FormatText(string title, IReadOnlyCollection<VersionChange> changes)
    {
        var sb = new StringBuilder();
        sb.AppendLine(title);
        if (changes.Count == 0)
        {
            sb.AppendLine();
            sb.AppendLine(L.T("No changes."));
            return sb.ToString().TrimEnd();
        }
        foreach (var g in changes.GroupBy(c => c.Area).OrderBy(g => g.Key))
        {
            sb.AppendLine();
            sb.AppendLine($"{AreaTitle(g.Key)} ({g.Count()})");
            foreach (var c in g) sb.AppendLine("  " + Describe(c));
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>Short summary such as "Mods: 3 · Configs: 5".</summary>
    public static string Summary(IReadOnlyCollection<VersionChange> changes) =>
        changes.Count == 0 ? L.T("No changes") : string.Join("  ·  ", changes.GroupBy(c => c.Area).OrderBy(g => g.Key).Select(g => $"{AreaTitle(g.Key)}: {g.Count()}"));
}
