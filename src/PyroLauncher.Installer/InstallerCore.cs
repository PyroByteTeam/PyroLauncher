using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using Microsoft.Win32;

namespace PyroLauncher.Installer;

public record InstalledInfo(Version Version, string Path);

/// <summary>Per-user install/update/uninstall of PyroLauncher. No admin rights required.</summary>
public static class InstallerCore
{
    public const string AppName = "PyroLauncher";
    public const string Publisher = "PyroByte";
    public const string ExeName = "PyroLauncher.exe";
    public const string SetupName = "PyroLauncher.Setup.exe";
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\PyroLauncher";
    private const string PackExtension = ".pyropack";
    private const string PackProgId = "PyroLauncher.pyropack";
    private const string ClassesKey = @"Software\Classes\";

    /// <summary>Per-user file type for .pyropack: Explorer shows the launcher's icon, and opening one starts the import.</summary>
    private static void RegisterFileType(string exe)
    {
        using (var prog = Registry.CurrentUser.CreateSubKey(ClassesKey + PackProgId))
        {
            prog.SetValue("", "PyroLauncher modpack");
            using (var icon = prog.CreateSubKey("DefaultIcon")) icon.SetValue("", $"\"{exe}\",0");
            using var cmd = prog.CreateSubKey(@"shell\open\command");
            cmd.SetValue("", $"\"{exe}\" \"%1\"");
        }
        using (var ext = Registry.CurrentUser.CreateSubKey(ClassesKey + PackExtension))
        {
            ext.SetValue("", PackProgId);
            ext.SetValue("Content Type", "application/zip");
            using var withList = ext.CreateSubKey("OpenWithProgids");
            withList.SetValue(PackProgId, Array.Empty<byte>(), RegistryValueKind.None);
        }
        NotifyAssociationsChanged();
    }

    private static void UnregisterFileType()
    {
        Registry.CurrentUser.DeleteSubKeyTree(ClassesKey + PackProgId, false);
        using (var ext = Registry.CurrentUser.OpenSubKey(ClassesKey + PackExtension))
            if (ext?.GetValue("") is string owner && owner != PackProgId) { NotifyAssociationsChanged(); return; }
        Registry.CurrentUser.DeleteSubKeyTree(ClassesKey + PackExtension, false);
        NotifyAssociationsChanged();
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

    /// <summary>SHCNE_ASSOCCHANGED: Explorer refreshes file icons without a sign-out.</summary>
    private static void NotifyAssociationsChanged() => SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);

    public static string DefaultInstallDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", AppName);

    public static string DefaultUserDataDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppName);

    /// <summary>The launcher folder (settings, accounts, skins, logs): the default, or the one chosen at install time.</summary>
    public static string UserDataDir => Storage.ReadLauncherDir() ?? DefaultUserDataDir;

    private static string StartMenuShortcut => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Programs), $"{AppName}.lnk");

    private static string DesktopShortcut => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), $"{AppName}.lnk");

    public static bool HasDesktopShortcut => File.Exists(DesktopShortcut);

    public static bool HasPayload => typeof(InstallerCore).Assembly.GetManifestResourceInfo("payload.zip") != null;

    public static Version? PayloadVersion()
    {
        using var zip = OpenPayload();
        if (zip?.GetEntry("version.txt") is not { } e) return null;
        using var r = new StreamReader(e.Open());
        return Version.TryParse(r.ReadToEnd().Trim(), out var v) ? v : null;
    }

    private static ZipArchive? OpenPayload()
    {
        var s = typeof(InstallerCore).Assembly.GetManifestResourceStream("payload.zip");
        return s == null ? null : new ZipArchive(s, ZipArchiveMode.Read);
    }

    public static InstalledInfo? GetInstalled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(UninstallKey);
        if (key == null) return null;
        var path = key.GetValue("InstallLocation") as string;
        var ver = key.GetValue("DisplayVersion") as string;
        if (path == null || !File.Exists(Path.Combine(path, ExeName))) return null;
        return new InstalledInfo(Version.TryParse(ver, out var v) ? v : new Version(0, 0), path);
    }

    /// <summary>Where the launcher folder, instances and game files go on a fresh install. <see cref="DeleteEntries"/> were
    /// confirmed by the user. <see cref="Existing"/>: connecting to data kept from an earlier install, so nothing is created
    /// or deleted, and its settings and accounts move to <see cref="LauncherDir"/> if that is a different folder.</summary>
    public record DataChoice(string LauncherDir, string InstancesDir, string GameDataDir, IReadOnlyList<string> DeleteEntries, bool Existing = false);

    /// <summary>A copy of the data made before anything is changed: <see cref="Items"/> go into <see cref="Folder"/>.
    /// <see cref="LauncherDir"/> and <see cref="InstancesDir"/> are where they came from, for the restore note.</summary>
    public record BackupChoice(string Folder, IReadOnlyList<Backup.Item> Items, string LauncherDir, string InstancesDir);

    public static async Task InstallAsync(string dir, bool desktopShortcut, IProgress<(string msg, double pct)> progress, DataChoice? data = null,
        BackupChoice? backup = null)
    {
        await Task.Run(() =>
        {
            progress.Report((Loc.T("Closing running launcher…"), 0.02));
            CloseRunning(dir);

            if (backup != null)
            {
                // After closing the launcher, so its files are complete; before anything is deleted or moved.
                var outer = progress;
                Backup.Create(backup.Folder, backup.Items, backup.LauncherDir, backup.InstancesDir,
                    (msg, pct) => outer.Report((msg, 0.02 + 0.48 * pct)));
                progress = new ScaledProgress(outer, 0.5);
            }

            using var zip = OpenPayload() ?? throw new InvalidOperationException(Loc.T("This setup has no launcher payload. Build it with build.ps1."));

            // A fresh start deletes exactly what the user was shown. Otherwise only the previous program goes: settings,
            // instances and game files may share its folder.
            if (data is { Existing: false }) Delete(data.DeleteEntries);
            else
            {
                IEnumerable<string> keep = Storage.DataFolders();
                if (data != null) keep = keep.Concat([data.LauncherDir, data.InstancesDir, data.GameDataDir]);
                Delete(ProgramEntries(dir, keep.ToList()));
            }
            Directory.CreateDirectory(dir);

            if (data != null)
            {
                progress.Report((Loc.T("Preparing the data folder…"), 0.04));
                // Connected folders are left alone (one may be on a drive that isn't plugged in right now).
                if (!data.Existing)
                {
                    Directory.CreateDirectory(data.InstancesDir);
                    Directory.CreateDirectory(data.GameDataDir);
                }
                // Throws before anything is switched, so a failed move leaves the earlier setup as it was.
                var previous = UserDataDir;
                Directory.CreateDirectory(data.LauncherDir);
                var moved = data.Existing ? Storage.CopyLauncherFiles(previous, data.LauncherDir) : [];
                Storage.WriteLauncherDir(data.LauncherDir);
                Storage.Save(data.InstancesDir, data.GameDataDir);
                Delete(moved);
                if (moved.Count > 0) TryDelete(Path.Combine(previous, "storage.json"));
            }

            var entries = zip.Entries.Where(e => e.Name.Length > 0 && e.FullName != "version.txt").ToList();
            var root = Path.GetFullPath(dir).TrimEnd('\\') + '\\';
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                var dest = Path.GetFullPath(Path.Combine(dir, e.FullName));
                if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                e.ExtractToFile(dest, true);
                progress.Report((Loc.F("Installing {0}", e.Name), 0.05 + 0.8 * (i + 1) / entries.Count));
            }

            progress.Report((Loc.T("Registering…"), 0.9));
            // Keep a copy of the setup for maintenance (update/uninstall from Apps & Features).
            var self = Environment.ProcessPath!;
            var setupCopy = Path.Combine(dir, SetupName);
            if (!string.Equals(Path.GetFullPath(self), Path.GetFullPath(setupCopy), StringComparison.OrdinalIgnoreCase))
                File.Copy(self, setupCopy, true);

            var exe = Path.Combine(dir, ExeName);
            CreateShortcut(StartMenuShortcut, exe, dir);
            if (desktopShortcut) CreateShortcut(DesktopShortcut, exe, dir);
            else TryDelete(DesktopShortcut);
            RegisterFileType(exe);

            var version = PayloadVersion()?.ToString(3) ?? "1.0.0";
            using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
            key.SetValue("DisplayName", AppName);
            key.SetValue("DisplayVersion", version);
            key.SetValue("Publisher", Publisher);
            key.SetValue("InstallLocation", dir);
            key.SetValue("DisplayIcon", exe);
            key.SetValue("UninstallString", $"\"{setupCopy}\" --uninstall");
            key.SetValue("ModifyPath", $"\"{setupCopy}\"");
            key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
            // The program only: its folder may hold gigabytes of instances too.
            var size = entries.Sum(e => e.Length) + new FileInfo(setupCopy).Length;
            key.SetValue("EstimatedSize", (int)(size / 1024), RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            Storage.RequestStartupCheck();
            progress.Report((Loc.T("Done"), 1));
        });
    }

    /// <summary>Squeezes 0..1 into <paramref name="from"/>..1 of <paramref name="inner"/>, on the caller's thread so the order is kept.</summary>
    private sealed class ScaledProgress(IProgress<(string msg, double pct)> inner, double from) : IProgress<(string msg, double pct)>
    {
        public void Report((string msg, double pct) p) => inner.Report((p.msg, from + (1 - from) * p.pct));
    }

    /// <summary>A group of user data that can optionally be removed on uninstall. Title and description are English keys for <see cref="Loc"/>.</summary>
    public record DataCategory(string Key, string Title, string Description, Func<IEnumerable<string>> Paths);

    /// <summary>Everything the uninstaller can remove. Add an entry here to offer another option.
    /// Instances and game files may live in custom folders (storage.json), so paths are resolved when needed.</summary>
    public static readonly DataCategory[] DataCategories =
    [
        new("instances", "Instances",
            "Worlds, mods, resource packs, shader packs, screenshots and play time of every instance and server pack.",
            () => Storage.InstancesSubfolders.Select(s => Path.Combine(Storage.InstancesDir, s))),
        new("settings", "Settings and accounts",
            "The settings folder: settings, accounts, saved skins, themes, sounds, logs and the record of where your data is.",
            () => Storage.LauncherFiles.Select(s => Path.Combine(UserDataDir, s))),
        new("downloads", "Downloaded files",
            "Shared game libraries, mod loader files, Java runtimes, caches and logs. They are downloaded again when needed.",
            () => Storage.GameDataSubfolders.Select(s => Path.Combine(Storage.GameDataDir, s))
                .Concat(new[] { "logs", "tools" }.Select(s => Path.Combine(UserDataDir, s)))),
    ];

    /// <summary>
    /// What an uninstall deletes. <see cref="Entries"/> are existing files and folders (a folder goes with everything in it);
    /// <see cref="EmptiedFolders"/> are the folders nothing is left in afterwards, so they go too, deepest first.
    /// <see cref="ForgottenData"/> are folders with data that is kept but no longer recorded anywhere.
    /// </summary>
    public record UninstallPlan(string? ProgramDir, string SettingsDir, List<string> Entries, List<string> EmptiedFolders,
        List<string> ForgottenData, bool ForgetSettingsDir);

    /// <summary>Worked out once, before anything is deleted, so the preview and the uninstall can't differ.</summary>
    public static UninstallPlan PlanUninstall(InstalledInfo? info, IReadOnlyCollection<string> removeData)
    {
        var launcherDir = UserDataDir;
        var folders = Storage.DataFolders().ToList();
        var all = DataCategories.All(c => removeData.Contains(c.Key));

        var entries = new List<string> { StartMenuShortcut, DesktopShortcut };
        if (info != null) entries.AddRange(ProgramEntries(info.Path, folders));
        foreach (var cat in DataCategories.Where(c => removeData.Contains(c.Key))) entries.AddRange(cat.Paths());
        // The launcher's record of its data: removed data mustn't be reported as lost after a reinstall.
        if (removeData.Count > 0) entries.Add(Path.Combine(launcherDir, "integrity.json"));
        if (all)
        {
            // Everything selected: the launcher's subfolders in every storage folder, and the whole default folder.
            entries.AddRange(folders.SelectMany(d => Storage.AllSubfolders.Select(s => Path.Combine(d, s))));
            if (Storage.SamePath(launcherDir, DefaultUserDataDir) && Directory.Exists(launcherDir))
                entries.AddRange(Directory.EnumerateFileSystemEntries(launcherDir));
        }
        entries = Storage.WithoutNested(entries.Where(e => File.Exists(e) || Directory.Exists(e)));

        // Folders that lose their last file. Deepest first, so a parent left with only empty folders goes too.
        var gone = new HashSet<string>(entries.Select(Path.GetFullPath), StringComparer.OrdinalIgnoreCase);
        var candidates = new List<string>(removeData.Count > 0 ? folders : []);
        if (info != null)
        {
            candidates.Add(info.Path);
            gone.Add(Path.GetFullPath(Path.Combine(info.Path, SetupName))); // the running setup goes last
        }
        var emptied = new List<string>();
        foreach (var dir in candidates.Select(c => Path.TrimEndingDirectorySeparator(Path.GetFullPath(c)))
                     .Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(c => c.Length))
        {
            if (!Directory.Exists(dir) || !Directory.EnumerateFileSystemEntries(dir).All(e => gone.Contains(Path.GetFullPath(e)))) continue;
            emptied.Add(dir);
            gone.Add(dir);
        }

        var forgetsData = removeData.Contains("settings");
        var forgotten = !forgetsData ? [] : new[] { Storage.InstancesDir, Storage.GameDataDir }
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(d => !Storage.SamePath(d, DefaultUserDataDir) && Storage.AllSubfolders.Select(s => Path.Combine(d, s))
                .Any(p => Storage.NonEmptyDir(p) && !gone.Contains(Path.GetFullPath(p))))
            .ToList();
        // The record of the settings folder stays while that folder still holds data, so a reinstall suggests it.
        var keptThere = Storage.AllSubfolders.Select(s => Path.Combine(launcherDir, s))
            .Any(p => Storage.NonEmptyDir(p) && !gone.Contains(Path.GetFullPath(p)));
        return new UninstallPlan(info?.Path, launcherDir, entries, emptied, forgotten, all || (forgetsData && !keptThere));
    }

    public static async Task UninstallAsync(UninstallPlan plan, IProgress<(string msg, double pct)> progress)
    {
        await Task.Run(() =>
        {
            progress.Report((Loc.T("Closing running launcher…"), 0.1));
            if (plan.ProgramDir != null) CloseRunning(plan.ProgramDir);

            progress.Report((Loc.T("Removing files…"), 0.4));
            Delete(plan.Entries);
            foreach (var dir in plan.EmptiedFolders)
            {
                // Not recursive: a folder something else appeared in stays.
                try { if (Directory.Exists(dir)) Directory.Delete(dir); } catch { }
            }
            if (plan.ForgetSettingsDir) Storage.ForgetLauncherDir();

            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
            UnregisterFileType();
            progress.Report((Loc.T("Done"), 1));
        });

        // The running setup may live inside the install folder; remove it (and the folder) once we exit.
        if (plan.ProgramDir != null) ScheduleFolderDeletion(plan.ProgramDir);
    }

    /// <summary>When started from the install folder, copy to %TEMP% and relaunch so the folder can be deleted.</summary>
    public static bool RelaunchFromTempIfNeeded(string[] args)
    {
        var info = GetInstalled();
        var self = Environment.ProcessPath!;
        if (info == null || !Path.GetFullPath(self).StartsWith(Path.GetFullPath(info.Path), StringComparison.OrdinalIgnoreCase)) return false;
        var temp = Path.Combine(Path.GetTempPath(), $"PyroLauncher.Setup.{Guid.NewGuid():N}.exe");
        File.Copy(self, temp, true);
        var psi = new ProcessStartInfo(temp) { UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.ArgumentList.Add("--from-temp");
        Process.Start(psi);
        return true;
    }

    private static void ScheduleFolderDeletion(string dir)
    {
        // rmdir without /s: the folder goes only when nothing is left in it.
        var cmd = $"/c timeout /t 2 /nobreak >nul & del /f /q \"{Path.Combine(dir, SetupName)}\" 2>nul & rmdir \"{dir}\" 2>nul";
        if (Environment.ProcessPath is { } self && self.Contains(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase))
            cmd += $" & del /f /q \"{self}\"";
        Process.Start(new ProcessStartInfo("cmd.exe", cmd) { CreateNoWindow = true, UseShellExecute = false });
    }

    public static bool IsLauncherRunning(string dir) => FindRunning(dir).Any();

    private static IEnumerable<Process> FindRunning(string dir)
    {
        var exe = Path.GetFullPath(Path.Combine(dir, ExeName));
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ExeName)))
        {
            string? path = null;
            try { path = p.MainModule?.FileName; } catch { }
            if (path != null && string.Equals(Path.GetFullPath(path), exe, StringComparison.OrdinalIgnoreCase)) yield return p;
        }
    }

    private static void CloseRunning(string dir)
    {
        foreach (var p in FindRunning(dir))
        {
            try
            {
                p.CloseMainWindow();
                if (!p.WaitForExit(5000)) p.Kill(true);
            }
            catch { }
        }
    }

    private static bool IsSelf(string path) =>
        Environment.ProcessPath is { } self && string.Equals(Path.GetFullPath(self), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase);

    private static void CreateShortcut(string lnkPath, string target, string workDir)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(lnkPath)!);
            var type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("WScript.Shell unavailable");
            dynamic shell = Activator.CreateInstance(type)!;
            dynamic lnk = shell.CreateShortcut(lnkPath);
            lnk.TargetPath = target;
            lnk.WorkingDirectory = workDir;
            lnk.IconLocation = target + ",0";
            lnk.Description = Loc.T("Minecraft launcher for modded instances");
            lnk.Save();
        }
        catch { /* shortcuts are a convenience */ }
    }

    /// <summary>
    /// What in the launcher's folder belongs to the program, so may be removed. The launcher's own settings and data
    /// names are left out, and so is any folder that is or holds one of <paramref name="keep"/>.
    /// </summary>
    public static List<string> ProgramEntries(string dir, IReadOnlyCollection<string> keep)
    {
        if (!Directory.Exists(dir)) return [];
        var reserved = Storage.LauncherFiles.Concat(Storage.AllSubfolders).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Directory.EnumerateFileSystemEntries(dir)
            .Where(e => !IsSelf(e) && !reserved.Contains(Path.GetFileName(e)))
            .Where(e => !(Directory.Exists(e) && keep.Any(k => !Storage.SamePath(k, dir) && Storage.IsInside(k, e))))
            .ToList();
    }

    private static void Delete(IEnumerable<string> entries)
    {
        foreach (var e in entries)
        {
            if (IsSelf(e)) continue;
            if (Directory.Exists(e)) TryDeleteDir(e); else TryDelete(e);
        }
    }

    private static void TryDelete(string path) { try { if (File.Exists(path)) File.Delete(path); } catch { } }
    private static void TryDeleteDir(string path) { try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch { } }
}
