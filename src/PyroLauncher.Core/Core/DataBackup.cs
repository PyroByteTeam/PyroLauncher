using System.IO;
using PyroLauncher.UI;

namespace PyroLauncher.Core;

/// <summary>
/// An optional copy of settings, accounts, instances and server packs, made before the launcher updates itself.
/// Downloaded game files, Java and caches are left out: they are downloaded again. A backup is never deleted automatically.
/// Same layout as the Windows setup's backups (PyroLauncher.Installer/Backup.cs).
/// </summary>
public static class DataBackup
{
    /// <summary>A file or folder to copy and where it goes, relative to the backup folder.</summary>
    public record Item(string Source, string Target);

    /// <summary>What the settings part of the launcher folder consists of (PyroLauncher.Installer/Storage.cs SettingsFiles).</summary>
    private static readonly string[] SettingsFiles =
        ["settings.json", "accounts.dat", "accounts.key", "skins", "themes", "sounds", "integrity.json", "storage.json"];

    /// <summary>Next to the program's folder on Windows, so on the same drive as the launcher; next to the data folder elsewhere,
    /// where the program may sit in a read-only or system location.</summary>
    public static string DefaultRoot
    {
        get
        {
            var near = OperatingSystem.IsWindows() && Path.GetDirectoryName(Environment.ProcessPath ?? "") is { Length: > 0 } app ? app : AppPaths.Root;
            near = Path.TrimEndingDirectorySeparator(near);
            return Path.Combine(Path.GetDirectoryName(near) ?? near, "PyroLauncher Backups");
        }
    }

    public static string InstancesDir => StorageLocations.Get(StorageRole.Instances);

    /// <summary>What exists of the settings, instances and server packs right now.</summary>
    public static List<Item> Items() =>
        SettingsFiles.Select(n => new Item(Path.Combine(AppPaths.Root, n), Path.Combine("settings", n)))
            .Concat(StorageLocations.Subfolders(StorageRole.Instances).Select(s => new Item(Path.Combine(InstancesDir, s), s)))
            .Where(i => File.Exists(i.Source) || Directory.Exists(i.Source))
            .ToList();

    private static readonly EnumerationOptions Recursive = new()
    {
        RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint,
    };

    public static long Measure(IEnumerable<Item> items)
    {
        long bytes = 0;
        foreach (var i in items)
        {
            try
            {
                if (File.Exists(i.Source)) bytes += new FileInfo(i.Source).Length;
                else foreach (var f in new DirectoryInfo(i.Source).EnumerateFiles("*", Recursive)) bytes += f.Length;
            }
            catch { }
        }
        return bytes;
    }

    public static long? FreeSpace(string path)
    {
        try { return Path.GetPathRoot(path) is { Length: > 0 } root ? new DriveInfo(root).AvailableFreeSpace : null; }
        catch { return null; }
    }

    /// <summary>The typed folder as a full path, or null when it isn't one.</summary>
    public static string? FullPath(string? text)
    {
        try
        {
            text = Environment.ExpandEnvironmentVariables(text?.Trim() ?? "");
            return Path.IsPathFullyQualified(text) ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(text)) : null;
        }
        catch { return null; }
    }

    /// <summary>Why the backup can't go to <paramref name="root"/>, or null when it can.</summary>
    public static string? Validate(string? root, IReadOnlyCollection<Item> items, long bytes)
    {
        if (root == null) return L.T("That backup folder isn't valid.");
        if (File.Exists(root)) return L.T("A file with that name already exists.");
        // A backup inside what it copies would copy itself.
        foreach (var i in items)
            if (StorageLocations.IsInside(root, i.Source) || StorageLocations.IsInside(i.Source, root))
                return L.T("The backup folder can't be inside the folders that are backed up, or contain them.");
        if (FreeSpace(root) is { } free && free < bytes)
            return L.F("Not enough free space for the backup: it needs {0}, but only {1} is free.",
                DownloadManager.FormatBytes(bytes), DownloadManager.FormatBytes(free));
        return null;
    }

    /// <summary>
    /// Copies everything to a new folder inside <paramref name="root"/>, named after the time and the current version, and writes
    /// a note on how to restore. Returns that folder. On failure the incomplete backup is removed and the error is rethrown.
    /// </summary>
    public static async Task<string> CreateAsync(string root, IProgress<double>? progress, CancellationToken ct = default)
    {
        var items = Items();
        var name = $"{DateTime.Now:yyyy-MM-dd HH-mm-ss} ({Updater.Current.ToString(3)})";
        var folder = Path.Combine(root, name);
        for (var n = 2; Directory.Exists(folder); n++) folder = Path.Combine(root, $"{name} {n}");

        await Task.Run(() =>
        {
            var total = Math.Max(1, Measure(items));
            long done = 0, lastReport = 0;
            try
            {
                Directory.CreateDirectory(folder);
                foreach (var item in items)
                {
                    var target = Path.Combine(folder, item.Target);
                    if (File.Exists(item.Source)) CopyFile(item.Source, target);
                    else CopyDirectory(item.Source, target);
                }
                File.WriteAllText(Path.Combine(folder, "README.txt"), L.F(
                    "PyroLauncher backup made on {0}.\n\nTo restore it, close PyroLauncher and copy back:\n  the contents of \"settings\" to {1}\n  \"instances\" and \"servers\" to {2}\n\nThis backup is never deleted automatically. Delete this folder yourself once you no longer need it.\n",
                    DateTime.Now.ToString("g", L.Culture), AppPaths.Root, InstancesDir).Replace("\n", Environment.NewLine));
            }
            catch (Exception ex)
            {
                try { if (Directory.Exists(folder)) Directory.Delete(folder, true); } catch { }
                if (ex is OperationCanceledException) throw;
                throw new IOException(L.F("The backup failed, so nothing was changed: {0}", ex.Message), ex);
            }

            void CopyFile(string from, string to)
            {
                ct.ThrowIfCancellationRequested();
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(from, to);
                done += new FileInfo(from).Length;
                // Instances can hold many thousands of small files: a few updates a second are enough.
                if (Environment.TickCount64 - lastReport < 100) return;
                lastReport = Environment.TickCount64;
                progress?.Report((double)done / total);
            }

            void CopyDirectory(string from, string to)
            {
                Directory.CreateDirectory(to);
                foreach (var f in Directory.EnumerateFiles(from)) CopyFile(f, Path.Combine(to, Path.GetFileName(f)));
                // Links and junctions are not followed: they may point back into the data or outside it.
                foreach (var d in new DirectoryInfo(from).EnumerateDirectories().Where(d => !d.Attributes.HasFlag(FileAttributes.ReparsePoint)))
                    CopyDirectory(d.FullName, Path.Combine(to, d.Name));
            }
        }, ct);
        Log.Info($"Data backed up to {folder}");
        return folder;
    }
}
