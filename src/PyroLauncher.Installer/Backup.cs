using System.IO;

namespace PyroLauncher.Installer;

/// <summary>
/// An optional copy of settings, accounts, instances and server packs, made before an install or update touches them.
/// Downloaded game files, Java and caches are left out: the launcher downloads them again. A backup is never deleted
/// automatically. Same layout as the launcher's own backups (PyroLauncher.Core/Core/DataBackup.cs).
/// </summary>
public static class Backup
{
    /// <summary>A file or folder to copy and where it goes, relative to the backup folder.</summary>
    public record Item(string Source, string Target);

    /// <summary>A folder next to the program's folder, so on the same drive as the launcher.</summary>
    public static string DefaultRoot(string programDir)
    {
        try
        {
            var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(programDir));
            return Path.Combine(Path.GetDirectoryName(full) ?? full, InstallerCore.AppName + " Backups");
        }
        catch { return Path.Combine(Path.GetDirectoryName(InstallerCore.DefaultInstallDir)!, InstallerCore.AppName + " Backups"); }
    }

    /// <summary>What exists of the settings in <paramref name="launcherDir"/> and the instances and server packs in <paramref name="instancesDir"/>.</summary>
    public static List<Item> Items(string launcherDir, string instancesDir) =>
        Storage.SettingsFiles.Append("storage.json")
            .Where(n => !n.EndsWith(".tmp", StringComparison.Ordinal))
            .Select(n => new Item(Path.Combine(launcherDir, n), Path.Combine("settings", n)))
            .Concat(Storage.InstancesSubfolders.Select(s => new Item(Path.Combine(instancesDir, s), s)))
            .Where(i => File.Exists(i.Source) || Directory.Exists(i.Source))
            .ToList();

    public static long Measure(IEnumerable<Item> items) => Storage.Measure(items.Select(i => i.Source)).Bytes;

    /// <summary>A new folder for one backup inside <paramref name="root"/>, named after the time and the version it was made from.</summary>
    public static string NewFolder(string root, Version? from)
    {
        var name = $"{DateTime.Now:yyyy-MM-dd HH-mm-ss}" + (from != null ? $" ({from.ToString(3)})" : "");
        var path = Path.Combine(root, name);
        for (var n = 2; Directory.Exists(path); n++) path = Path.Combine(root, $"{name} {n}");
        return path;
    }

    /// <summary>Why the backup can't go to <paramref name="root"/>, or null when it can.</summary>
    public static string? Validate(string root, IReadOnlyCollection<Item> items, long bytes)
    {
        if (File.Exists(root)) return Loc.T("A file with that name already exists.");
        // A backup inside what it copies would copy itself.
        foreach (var i in items)
            if (Storage.IsInside(root, i.Source) || Storage.IsInside(i.Source, root))
                return Loc.T("The backup folder can't be inside the folders that are backed up, or contain them.");
        if (FreeSpace(root) is { } free && free < bytes)
            return Loc.F("Not enough free space for the backup: it needs {0}, but only {1} is free.", Storage.FormatBytes(bytes), Storage.FormatBytes(free));
        return null;
    }

    public static long? FreeSpace(string path)
    {
        try { return Path.GetPathRoot(path) is { Length: > 0 } root ? new DriveInfo(root).AvailableFreeSpace : null; }
        catch { return null; }
    }

    /// <summary>
    /// Copies <paramref name="items"/> into <paramref name="folder"/>, which must not exist yet, and writes a note on how to restore.
    /// On failure the incomplete backup is removed and the error is rethrown.
    /// </summary>
    public static void Create(string folder, IReadOnlyList<Item> items, string launcherDir, string instancesDir,
        Action<string, double> progress)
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
            File.WriteAllText(Path.Combine(folder, "README.txt"), Loc.F(
                "PyroLauncher backup made on {0}.\r\n\r\nTo restore it, close PyroLauncher and copy back:\r\n  the contents of \"settings\" to {1}\r\n  \"instances\" and \"servers\" to {2}\r\n\r\nThis backup is never deleted automatically. Delete this folder yourself once you no longer need it.\r\n",
                DateTime.Now.ToString("g", Loc.Culture), launcherDir, instancesDir));
        }
        catch (Exception ex)
        {
            try { if (Directory.Exists(folder)) Directory.Delete(folder, true); } catch { }
            throw new IOException(Loc.F("The backup failed, so nothing was changed: {0}", ex.Message), ex);
        }

        void CopyFile(string from, string to)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(from, to);
            done += new FileInfo(from).Length;
            // Instances can hold many thousands of small files: a few updates a second are enough.
            if (Environment.TickCount64 - lastReport < 100) return;
            lastReport = Environment.TickCount64;
            progress(Loc.F("Backing up {0}", Path.GetFileName(from)), (double)done / total);
        }

        void CopyDirectory(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var f in Directory.EnumerateFiles(from)) CopyFile(f, Path.Combine(to, Path.GetFileName(f)));
            // Links and junctions are not followed: they may point back into the data or outside it.
            foreach (var d in new DirectoryInfo(from).EnumerateDirectories().Where(d => !d.Attributes.HasFlag(FileAttributes.ReparsePoint)))
                CopyDirectory(d.FullName, Path.Combine(to, d.Name));
        }
    }
}
