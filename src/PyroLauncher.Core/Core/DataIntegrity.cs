using System.IO;
using System.Text.Json;
using PyroLauncher.Accounts;
using PyroLauncher.Instances;
using PyroLauncher.Servers;
using PyroLauncher.UI;

namespace PyroLauncher.Core;

/// <summary>An instance or server pack as recorded in <see cref="DataSnapshot"/>: its folder name and display name.</summary>
public class SnapshotEntry
{
    public string Folder { get; set; } = "";
    public string Name { get; set; } = "";
}

/// <summary>What the launcher had at the end of its last run (integrity.json in the launcher folder), so the
/// start-up check after an update or reinstall can tell whether anything went missing.</summary>
public class DataSnapshot
{
    public string Version { get; set; } = "";
    public DateTime Saved { get; set; }
    public string? InstancesDir { get; set; }
    public string? GameDataDir { get; set; }
    public List<SnapshotEntry> Instances { get; set; } = [];
    public List<SnapshotEntry> ServerPacks { get; set; } = [];
    public int Accounts { get; set; }
    public int Skins { get; set; }
    public int Themes { get; set; }
    public int Sounds { get; set; }
    public int GameVersions { get; set; }
    public int JavaRuntimes { get; set; }
}

public enum CheckState { Pending, Running, Ok, Warning, Error }

/// <summary>What kind of problem a check found; picks the fix guide (see <see cref="CheckGuides"/>).</summary>
public enum ProblemKind
{
    StorageUnavailable, NotWritable, StorageMoved, SettingsRestored, SettingsUnreadable, AccountsUnreadable, AccountsFewer,
    ItemsMissing, ItemRestored, ItemUnreadable, PersonalFewer, VersionMismatch, CheckFailed,
}

/// <summary>A note under a start-up check row; errors are things that went missing, warnings things to look at.
/// <see cref="Path"/> is the folder or file it is about, opened from its fix guide.</summary>
public record CheckProblem(string Text, bool IsError, ProblemKind Kind, string? Path = null)
{
    public static CheckProblem Error(ProblemKind kind, string text, string? path = null) => new(text, true, kind, path);
    public static CheckProblem Warning(ProblemKind kind, string text, string? path = null) => new(text, false, kind, path);
}

/// <summary>Outcome of one start-up check. <see cref="Problems"/> are shown under the detail line, errors first.</summary>
public record CheckResult(CheckState State, string Detail, IReadOnlyList<CheckProblem> Problems)
{
    public static CheckResult From(string detail, IEnumerable<CheckProblem> problems)
    {
        var list = problems.OrderByDescending(p => p.IsError).ToList();
        var state = list.Any(p => p.IsError) ? CheckState.Error : list.Count > 0 ? CheckState.Warning : CheckState.Ok;
        return new CheckResult(state, detail, list);
    }
}

/// <summary>Why the start-up check runs this time.</summary>
public enum CheckReason { FirstRun, Updated, Downgraded, Reinstalled, Recovered }

/// <summary>
/// Start-up data check: decides when it is needed (first run, a different launcher version, a run of the Windows setup, or a
/// file that had to be recovered), repairs what can be repaired before anything is loaded, and compares what is there with
/// what the last run recorded.
/// </summary>
public static class DataIntegrity
{
    public static string SnapshotFile => Path.Combine(AppPaths.Root, "integrity.json");

    /// <summary>The Windows setup sets this after every install, update or repair (keep in sync with PyroLauncher.Installer/InstallerCore.cs).</summary>
    private const string RegistryKey = @"Software\PyroByte\PyroLauncher";
    private const string PendingValue = "PendingCheck";

    /// <summary>The snapshot written by the last run, read before anything can overwrite it.</summary>
    public static DataSnapshot? Previous { get; private set; }
    /// <summary>settings.json was there (or could be restored) at start-up.</summary>
    public static bool SettingsExisted { get; private set; }
    /// <summary>Files repaired or set aside before loading, for the Settings step. Translated when shown: the language isn't
    /// known yet when the launcher files are repaired.</summary>
    public static List<Func<CheckProblem>> SettingsNotes { get; } = [];
    /// <summary>Instance and server pack configs repaired or set aside, for their steps.</summary>
    public static List<Func<CheckProblem>> InstanceNotes { get; } = [];
    public static List<Func<CheckProblem>> ServerPackNotes { get; } = [];
    /// <summary>Files already restored or copied aside this session, so checking again doesn't do it twice.</summary>
    private static readonly HashSet<string> Handled = new(StringComparer.OrdinalIgnoreCase);

    public static Version Current => new(Updater.Current.Major, Updater.Current.Minor, Math.Max(0, Updater.Current.Build));

    /// <summary>Before <see cref="AppPaths.Ensure"/>: finishes saves that were cut off and sets aside launcher files that can't be
    /// read, so loading them can't fall back to defaults that are later saved over the user's data.</summary>
    public static void Preflight()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Root);
            Previous = ReadSnapshot();
            RecoverJson(AppPaths.SettingsFile, SettingsNotes, () => L.T("Settings"), true);
            RecoverJson(StorageLocations.ConfigFile, SettingsNotes, () => L.T("Storage folders"), true);
            SettingsExisted = File.Exists(AppPaths.SettingsFile);
        }
        catch (Exception ex) { Log.Error("Start-up data check failed before loading", ex); }
    }

    /// <summary>After <see cref="AppPaths.Ensure"/> and before instances and server packs load: the same for their configs.</summary>
    public static void RecoverConfigs()
    {
        try
        {
            foreach (var dir in SafeDirs(AppPaths.Instances))
            {
                var name = Path.GetFileName(dir);
                RecoverJson(Path.Combine(dir, "instance.json"), InstanceNotes, () => name, false);
            }
            foreach (var dir in SafeDirs(AppPaths.ServerPacks))
            {
                var name = Path.GetFileName(dir);
                RecoverJson(Path.Combine(dir, "server.json"), ServerPackNotes, () => name, false);
                RecoverJson(Path.Combine(dir, "instance.json"), ServerPackNotes, () => name, false);
            }
        }
        catch (Exception ex) { Log.Error("Recovering instance configs failed", ex); }
    }

    /// <summary>
    /// A missing file whose ".tmp" (a save cut off between writing and renaming) is readable is put back. A file that can't be
    /// read as JSON is copied aside as "name.broken-date", so the default the launcher falls back to never replaces the only copy.
    /// </summary>
    private static void RecoverJson(string path, List<Func<CheckProblem>> notes, Func<string> label, bool launcherFile)
    {
        if (Handled.Contains(path)) return;
        var tmp = path + ".tmp";
        if (!File.Exists(path) && File.Exists(tmp) && IsJson(tmp))
        {
            File.Move(tmp, path);
            Handled.Add(path);
            Log.Warn($"Restored {path} from an unfinished save");
            notes.Add(() => CheckProblem.Warning(launcherFile ? ProblemKind.SettingsRestored : ProblemKind.ItemRestored,
                L.F("{0}: restored from a save that was cut off", label()), path));
            return;
        }
        if (!File.Exists(path) || IsJson(path)) return;
        var copy = $"{path}.broken-{DateTime.Now:yyyyMMdd-HHmmss}";
        File.Copy(path, copy, true);
        Handled.Add(path);
        Log.Warn($"{path} can't be read; a copy was kept as {copy}");
        var copyName = Path.GetFileName(copy);
        notes.Add(() => CheckProblem.Warning(launcherFile ? ProblemKind.SettingsUnreadable : ProblemKind.ItemUnreadable,
            L.F("{0}: the file couldn't be read, so a copy was kept as {1}", label(), copyName), copy));
    }

    /// <summary>"Check again": reads storage.json, accounts, instances and server packs once more, e.g. after a drive was plugged
    /// back in or a folder was restored. The baseline stays the last run's snapshot.</summary>
    public static void Recheck()
    {
        StorageLocations.Reload();
        AppPaths.Ensure();
        RecoverConfigs();
        AccountManager.Load();
        InstanceManager.LoadAll();
        ServerPackManager.LoadAll();
    }

    private static bool IsJson(string path)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            return true;
        }
        catch { return false; }
    }

    private static string[] SafeDirs(string dir)
    {
        try { return Directory.Exists(dir) ? Directory.GetDirectories(dir) : []; }
        catch { return []; }
    }

    private static int CountEntries(string dir, string pattern = "*")
    {
        try { return Directory.Exists(dir) ? Directory.EnumerateFileSystemEntries(dir, pattern).Count() : 0; }
        catch { return 0; }
    }

    // ---- When to check ----

    /// <summary>Null when this start needs no check.</summary>
    public static CheckReason? Reason()
    {
        if (SettingsNotes.Count > 0 || InstanceNotes.Count > 0 || ServerPackNotes.Count > 0) return CheckReason.Recovered;
        if (Previous == null) return SettingsExisted ? CheckReason.Updated : CheckReason.FirstRun;
        if (PreviousVersion is { } v && v < Current) return CheckReason.Updated;
        if (PreviousVersion is { } d && d > Current) return CheckReason.Downgraded;
        if (PreviousVersion == null) return CheckReason.Updated;
        return InstallerPending() ? CheckReason.Reinstalled : null;
    }

    public static Version? PreviousVersion =>
        Version.TryParse(Previous?.Version, out var v) ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : null;

    private static bool InstallerPending()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RegistryKey);
            return key?.GetValue(PendingValue) is int n && n != 0;
        }
        catch { return false; }
    }

    /// <summary>A check is waiting or running: the last run's snapshot stays the baseline until it's finished.</summary>
    public static bool CheckPending { get; set; }

    /// <summary>The check is finished: the setup's request is answered and this state becomes the new baseline.</summary>
    public static void Complete()
    {
        CheckPending = false;
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RegistryKey, true);
                key?.DeleteValue(PendingValue, false);
            }
            catch (Exception ex) { Log.Warn("Clearing the setup's check request failed: " + ex.Message); }
        }
        SaveSnapshot();
    }

    // ---- Snapshot ----

    private static DataSnapshot? ReadSnapshot()
    {
        try { return File.Exists(SnapshotFile) ? JsonSerializer.Deserialize<DataSnapshot>(File.ReadAllText(SnapshotFile), JsonUtil.Options) : null; }
        catch (Exception ex)
        {
            Log.Warn("integrity.json can't be read: " + ex.Message);
            return null;
        }
    }

    private static readonly object SnapshotGate = new();

    /// <summary>Records the current state. Skipped while a check is pending, and while a storage folder is unavailable: the
    /// instances on it would look deleted.</summary>
    public static void SaveSnapshot()
    {
        if (CheckPending || AppPaths.UnavailableRoot != null || StorageLocations.Unavailable.Count > 0) return;
        try
        {
            var snapshot = Take();
            lock (SnapshotGate) JsonUtil.Save(SnapshotFile, snapshot);
        }
        catch (Exception ex) { Log.Warn("Saving integrity.json failed: " + ex.Message); }
    }

    private static int _saveQueued;

    /// <summary>Saves the snapshot shortly after instances, server packs or accounts change, so a crash doesn't leave an old one.</summary>
    public static void QueueSave()
    {
        if (Interlocked.Exchange(ref _saveQueued, 1) == 1) return;
        _ = Task.Run(async () =>
        {
            await Task.Delay(2000);
            Interlocked.Exchange(ref _saveQueued, 0);
            Ui.Run(SaveSnapshot);
        });
    }

    private static DataSnapshot Take() => new()
    {
        Version = Current.ToString(3),
        Saved = DateTime.Now,
        InstancesDir = StorageLocations.Get(StorageRole.Instances),
        GameDataDir = StorageLocations.Get(StorageRole.GameData),
        Instances = InstanceManager.Instances.Select(i => new SnapshotEntry { Folder = Path.GetFileName(i.Dir), Name = i.Name }).ToList(),
        ServerPacks = ServerPackManager.Packs.Select(p => new SnapshotEntry { Folder = Path.GetFileName(p.Dir), Name = p.Name }).ToList(),
        Accounts = AccountManager.Accounts.Count,
        Skins = CountSkins(),
        Themes = CountEntries(ThemesDir),
        Sounds = CountEntries(SoundsDir),
        GameVersions = CountEntries(AppPaths.Versions),
        JavaRuntimes = SafeDirs(AppPaths.Java).Length,
    };

    private static string ThemesDir => Path.Combine(AppPaths.Root, "themes");
    private static string SoundsDir => Path.Combine(AppPaths.Root, "sounds");
    private static int CountSkins() => CountEntries(AppPaths.Skins, "*.png");

    // ---- Checks ----

    /// <summary>The program itself: the version the Windows setup recorded, and update downloads left in the temp folder.</summary>
    public static CheckResult CheckProgram()
    {
        var problems = new List<CheckProblem>();
        var current = Current.ToString(3);
        var detail = PreviousVersion is { } prev && prev != Current
            ? L.F("Updated from {0} to {1}", prev.ToString(3), current)
            : L.F("Version {0}", current);

        if (OperatingSystem.IsWindows() && Updater.DetectInstall() == InstallKind.WindowsSetup)
        {
            try
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\PyroLauncher");
                if (key?.GetValue("DisplayVersion") is string recorded && Version.TryParse(recorded, out var rv)
                    && new Version(rv.Major, rv.Minor, Math.Max(0, rv.Build)) != Current)
                    problems.Add(CheckProblem.Warning(ProblemKind.VersionMismatch,
                        L.F("Windows lists version {0} as installed, but {1} is running. Run the setup again if something doesn't work.", recorded, current)));
            }
            catch { }
        }

        var removed = 0;
        foreach (var dir in SafeDirs(Path.GetTempPath()).Where(d => Path.GetFileName(d).StartsWith("PyroLauncher-update-", StringComparison.OrdinalIgnoreCase)))
        {
            try { Directory.Delete(dir, true); removed++; }
            catch { /* the setup that ran from it may still be open */ }
        }
        if (removed > 0) detail += " · " + L.T("leftover update files removed");
        return CheckResult.From(detail, problems);
    }

    /// <summary>Every data folder is there and can be written to.</summary>
    public static CheckResult CheckFolders()
    {
        var problems = new List<CheckProblem>();
        if (AppPaths.UnavailableRoot is { } root)
            problems.Add(CheckProblem.Error(ProblemKind.StorageUnavailable,
                L.F("{0} isn't available, so the default folder is used until it's back: {1}", L.T("Settings folder"), root), root));
        foreach (var (role, dir) in StorageLocations.Unavailable)
            problems.Add(CheckProblem.Error(ProblemKind.StorageUnavailable,
                L.F("{0} isn't available, so the default folder is used until it's back: {1}", RoleName(role), dir), dir));

        var folders = new[] { AppPaths.Root, StorageLocations.Get(StorageRole.Instances), StorageLocations.Get(StorageRole.GameData) }
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var dir in folders)
            if (!CanWrite(dir)) problems.Add(CheckProblem.Error(ProblemKind.NotWritable, L.F("Can't write to {0}", dir), dir));

        if (Previous != null && StorageLocations.Unavailable.Count == 0)
        {
            foreach (var (role, before) in new[] { (StorageRole.Instances, Previous.InstancesDir), (StorageRole.GameData, Previous.GameDataDir) })
                if (before != null && !StorageLocations.SamePath(before, StorageLocations.Get(role)) && Directory.Exists(before))
                    problems.Add(CheckProblem.Warning(ProblemKind.StorageMoved,
                        L.F("{0} was {1} last time and is {2} now.", RoleName(role), before, StorageLocations.Get(role)), before));
        }
        var detail = problems.Any(p => p.IsError) ? L.T("Some folders can't be used") : L.T("All data folders can be used");
        return CheckResult.From(detail, problems);
    }

    private static string RoleName(StorageRole role) =>
        role == StorageRole.Instances ? L.T("Instances folder") : L.T("Game files and cache folder");

    private static bool CanWrite(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            var probe = Path.Combine(dir, $".write-test-{Guid.NewGuid():N}");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch { return false; }
    }

    /// <summary>Settings and accounts were read, and no account disappeared.</summary>
    public static CheckResult CheckSettings()
    {
        var problems = SettingsNotes.Select(n => n()).ToList();
        if (AccountManager.LoadError is { } err)
            problems.Add(CheckProblem.Error(ProblemKind.AccountsUnreadable, err, AppPaths.AccountsFile));
        var accounts = AccountManager.Accounts.Count;
        if (Previous != null && accounts < Previous.Accounts && AccountManager.LoadError == null)
            problems.Add(CheckProblem.Warning(ProblemKind.AccountsFewer, L.F("{0} accounts were saved last time, {1} now.", Previous.Accounts, accounts)));
        var detail = accounts == 0 ? L.T("Settings read, no accounts yet") : L.F("Settings read, accounts: {0}", accounts);
        return CheckResult.From(detail, problems);
    }

    public static CheckResult CheckInstances() =>
        CheckList(InstanceManager.Instances.Select(i => Path.GetFileName(i.Dir)).ToList(), Previous?.Instances, AppPaths.Instances,
            ["instance.json"], InstanceNotes, Previous?.InstancesDir,
            L.T("No instances yet"), n => L.F("Instances: {0}, all in place", n), n => L.F("Instances found from before: {0}", n));

    public static CheckResult CheckServerPacks() =>
        CheckList(ServerPackManager.Packs.Select(p => Path.GetFileName(p.Dir)).ToList(), Previous?.ServerPacks, AppPaths.ServerPacks,
            ["server.json", "instance.json"], ServerPackNotes, Previous?.InstancesDir,
            L.T("No server packs yet"), n => L.F("Server packs: {0}, all in place", n), n => L.F("Server packs found from before: {0}", n));

    /// <summary>
    /// Compares the loaded folders with the last snapshot. Missing ones are errors; a folder that is there but couldn't be loaded
    /// (config missing or unreadable) is a warning, since its files are still on disk.
    /// </summary>
    private static CheckResult CheckList(List<string> loaded, List<SnapshotEntry>? before, string root, string[] configs, List<Func<CheckProblem>> notes,
        string? previousStorage, string none, Func<int, string> allThere, Func<int, string> foundOld)
    {
        var problems = notes.Select(n => n()).ToList();
        var have = loaded.ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var dir in SafeDirs(root))
        {
            var name = Path.GetFileName(dir);
            if (have.Contains(name) || name.StartsWith('.')) continue;
            if (CountEntries(dir) == 0) continue;
            var missing = configs.FirstOrDefault(c => !File.Exists(Path.Combine(dir, c)));
            problems.Add(CheckProblem.Warning(ProblemKind.ItemUnreadable, missing != null
                ? L.F("{0} isn't shown: {1} is missing. Its files are still in {2}", name, missing, dir)
                : L.F("{0} isn't shown: its settings can't be read. Its files are still in {1}", name, dir), dir));
        }

        var missingCount = 0;
        if (before != null)
        {
            var gone = before.Where(e => !have.Contains(e.Folder) && !Directory.Exists(Path.Combine(root, e.Folder))).ToList();
            missingCount = gone.Count;
            if (gone.Count > 0)
            {
                var names = string.Join(", ", gone.Select(e => string.IsNullOrEmpty(e.Name) ? e.Folder : e.Name));
                var text = L.F("Missing since last time: {0}", names);
                var where = root;
                if (previousStorage != null && !StorageLocations.SamePath(previousStorage, Path.GetDirectoryName(root)!))
                {
                    where = Path.Combine(previousStorage, Path.GetFileName(root));
                    text += " " + L.F("They were in {0}", where);
                }
                problems.Add(CheckProblem.Error(ProblemKind.ItemsMissing, text, where));
            }
        }

        var detail = loaded.Count == 0 ? none : before == null ? foundOld(loaded.Count) : allThere(loaded.Count);
        if (missingCount > 0) detail = L.F("{0} of {1} found", loaded.Count, before!.Count);
        return CheckResult.From(detail, problems);
    }

    /// <summary>Saved skins, themes and sounds kept in the launcher folder.</summary>
    public static CheckResult CheckPersonal()
    {
        var problems = new List<CheckProblem>();
        int skins = CountSkins(), themes = CountEntries(ThemesDir), sounds = CountEntries(SoundsDir);
        if (Previous != null)
        {
            if (skins < Previous.Skins)
                problems.Add(CheckProblem.Warning(ProblemKind.PersonalFewer, L.F("Saved skins: {0} last time, {1} now", Previous.Skins, skins), AppPaths.Skins));
            if (themes < Previous.Themes)
                problems.Add(CheckProblem.Warning(ProblemKind.PersonalFewer, L.F("Custom themes: {0} last time, {1} now", Previous.Themes, themes), ThemesDir));
            if (sounds < Previous.Sounds)
                problems.Add(CheckProblem.Warning(ProblemKind.PersonalFewer, L.F("Custom sounds: {0} last time, {1} now", Previous.Sounds, sounds), SoundsDir));
        }
        return CheckResult.From(L.F("Skins: {0} · themes: {1} · sounds: {2}", skins, themes, sounds), problems);
    }

    /// <summary>Shared game files and Java. They are downloaded again when needed, so fewer than before is only noted.</summary>
    public static CheckResult CheckGameFiles()
    {
        int versions = CountEntries(AppPaths.Versions), java = SafeDirs(AppPaths.Java).Length;
        var detail = L.F("Game versions: {0} · Java runtimes: {1}", versions, java);
        if (Previous != null && (versions < Previous.GameVersions || java < Previous.JavaRuntimes))
            detail += " · " + L.T("missing files are downloaded again when needed");
        return CheckResult.From(detail, []);
    }
}
