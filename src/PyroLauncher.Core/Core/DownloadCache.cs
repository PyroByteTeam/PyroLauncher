using System.IO;
using PyroLauncher.Content;

namespace PyroLauncher.Core;

/// <summary>The kinds of downloaded files the user can clear (Settings → Storage). All of them can be downloaded again.</summary>
public enum CacheKind
{
    /// <summary>Forge / NeoForge installers and Java archives.</summary>
    Installers,
    /// <summary>Downloaded modpack and server pack archives.</summary>
    Modpacks,
    /// <summary>Pictures from Modrinth / CurseForge and icons read from local mods.</summary>
    Images,
}

/// <summary>Measures and clears the download cache. Code that downloads into it holds the file with <see cref="Use"/>,
/// so it is never deleted while an install still needs it.</summary>
public static class DownloadCache
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, Holder> Held = new(OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);

    private sealed class Holder
    {
        public int Users;
        /// <summary>An install that used the file finished, so it can go once the last user lets go.</summary>
        public bool Installed;
    }

    private static string[] Folders(CacheKind kind)
    {
        string[] names = kind switch
        {
            CacheKind.Installers => ["installers", "java"],
            CacheKind.Modpacks => ["modpacks", "serverpacks"],
            _ => ["images", "icons"],
        };
        return names.Select(n => Path.Combine(AppPaths.Cache, n)).ToArray();
    }

    public static bool AutoDelete(CacheKind kind)
    {
        var s = SettingsService.Current;
        return kind switch
        {
            CacheKind.Installers => s.AutoDeleteInstallers,
            CacheKind.Modpacks => s.AutoDeleteModpacks,
            _ => s.AutoDeleteImages,
        };
    }

    public static void SetAutoDelete(CacheKind kind, bool value)
    {
        var s = SettingsService.Current;
        switch (kind)
        {
            case CacheKind.Installers: s.AutoDeleteInstallers = value; break;
            case CacheKind.Modpacks: s.AutoDeleteModpacks = value; break;
            default: s.AutoDeleteImages = value; break;
        }
        SettingsService.Save();
    }

    public static long Size(CacheKind kind) => Folders(kind).Sum(StorageUsage.DirSize);

    /// <summary>Holds a cache file while it is downloaded and installed from. Call <see cref="Lease.Installed"/> on success.</summary>
    public static Lease Use(CacheKind kind, string path)
    {
        path = Path.GetFullPath(path);
        lock (Gate)
        {
            if (!Held.TryGetValue(path, out var h)) Held[path] = h = new Holder();
            h.Users++;
        }
        return new Lease(kind, path);
    }

    public sealed class Lease(CacheKind kind, string path) : IDisposable
    {
        private bool _installed, _disposed;

        public void Installed() => _installed = true;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            lock (Gate)
            {
                var h = Held[path];
                h.Installed |= _installed;
                if (--h.Users > 0) return;
                Held.Remove(path);
                if (!h.Installed || !AutoDelete(kind)) return;
                TryDelete(path);
                TryDelete(path + ".log"); // Forge installers write their log next to themselves
            }
        }
    }

    /// <summary>Called when an install or import has fully succeeded. Images don't belong to one install, so all of them go.</summary>
    public static void InstallFinished()
    {
        if (AutoDelete(CacheKind.Images)) _ = ClearAsync(CacheKind.Images);
    }

    /// <summary>Deletes everything of one kind. The folders stay, and so do files an install is using right now.</summary>
    /// <returns>Bytes freed, and how many files couldn't be deleted because they are in use.</returns>
    public static Task<(long Freed, int Skipped)> ClearAsync(CacheKind kind) => Task.Run(() =>
    {
        long freed = 0;
        var skipped = 0;
        // Forget the cached mod metadata first, so the icons are read from the mods again instead of staying blank.
        if (kind == CacheKind.Images) MetaCache.ForgetIcons();
        foreach (var dir in Folders(kind))
        {
            if (!Directory.Exists(dir)) continue;
            try
            {
                foreach (var file in new DirectoryInfo(dir).EnumerateFiles("*", StorageLocations.Enumerate))
                {
                    lock (Gate)
                    {
                        // Also covers the ".part" and ".log" files that sit next to a held download.
                        if (Held.Keys.Any(k => file.FullName.StartsWith(k, StringComparison.OrdinalIgnoreCase))) { skipped++; continue; }
                        try
                        {
                            var length = file.Length;
                            if (file.IsReadOnly) file.IsReadOnly = false;
                            file.Delete();
                            freed += length;
                        }
                        catch (Exception ex) { skipped++; Log.Warn($"Could not delete {file.FullName}: {ex.Message}"); }
                    }
                }
                // Deepest first; a folder that still holds something stays.
                foreach (var sub in Directory.GetDirectories(dir, "*", StorageLocations.Enumerate).OrderByDescending(d => d.Length))
                    try { Directory.Delete(sub); } catch { }
            }
            catch (Exception ex) { Log.Warn($"Could not clear {dir}: {ex.Message}"); }
        }
        return (freed, skipped);
    });

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) { Log.Warn($"Could not delete {path}: {ex.Message}"); }
    }
}
