using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace PyroLauncher.Installer;

/// <summary>
/// The setup's side of the launcher's storage.json (PyroLauncher.Core/Core/Storage.cs): where instances and game files live.
/// Settings and accounts stay in <see cref="InstallerCore.UserDataDir"/>, which the registry records when it isn't the default
/// (PyroLauncher.Core/Core/AppPaths.cs reads it).
/// </summary>
public static class Storage
{
    public static string ConfigFile => Path.Combine(InstallerCore.UserDataDir, "storage.json");

    // ---- Launcher folder ----

    private const string LauncherKey = @"Software\PyroByte\PyroLauncher";
    private const string LauncherValue = "LauncherDir";

    /// <summary>What the "Settings and accounts" part of the launcher folder consists of.</summary>
    public static readonly string[] SettingsFiles =
        ["settings.json", "settings.json.tmp", "accounts.dat", "accounts.key", "skins", "themes", "sounds", "integrity.json"];

    /// <summary>Everything the launcher itself puts in its folder, apart from the storage subfolders.</summary>
    public static string[] LauncherFiles => [.. SettingsFiles, "storage.json", "storage.json.tmp", "logs", "tools"];

    public static string? ReadLauncherDir()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(LauncherKey);
            return key?.GetValue(LauncherValue) is string dir && Path.IsPathFullyQualified(dir) ? dir : null;
        }
        catch { return null; }
    }

    public static void WriteLauncherDir(string dir)
    {
        if (SamePath(dir, InstallerCore.DefaultUserDataDir)) { ForgetLauncherDir(); return; }
        using var key = Registry.CurrentUser.CreateSubKey(LauncherKey);
        key.SetValue(LauncherValue, Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir)));
    }

    public static void ForgetLauncherDir() => Registry.CurrentUser.DeleteSubKeyTree(LauncherKey, false);

    /// <summary>Asks the launcher to run its start-up data check on its next start (PyroLauncher.Core/Core/DataIntegrity.cs clears it).</summary>
    public static void RequestStartupCheck()
    {
        using var key = Registry.CurrentUser.CreateSubKey(LauncherKey);
        key.SetValue("PendingCheck", 1, RegistryValueKind.DWord);
    }

    /// <summary>
    /// Copies settings, accounts, themes and the like to a new launcher folder. What is already there wins and is not
    /// overwritten. Returns the originals that were copied, to be deleted once the new folder is in use.
    /// </summary>
    public static List<string> CopyLauncherFiles(string from, string to)
    {
        var copied = new List<string>();
        if (SamePath(from, to) || !Directory.Exists(from)) return copied;
        // Accounts and their key belong together, so a folder with its own settings or accounts is taken as it is.
        if (File.Exists(Path.Combine(to, "settings.json")) || File.Exists(Path.Combine(to, "accounts.dat"))) return copied;
        foreach (var name in SettingsFiles.Append("tools"))
        {
            if (name.EndsWith(".tmp", StringComparison.Ordinal)) continue;
            var source = Path.Combine(from, name);
            var target = Path.Combine(to, name);
            if (File.Exists(target) || Directory.Exists(target)) continue;
            if (File.Exists(source)) File.Copy(source, target);
            else if (Directory.Exists(source)) CopyDirectory(source, target);
            else continue;
            copied.Add(source);
        }
        return copied;
    }

    private static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
        foreach (var d in Directory.GetDirectories(from)) CopyDirectory(d, Path.Combine(to, Path.GetFileName(d)));
    }

    /// <summary>Nothing in it but what the launcher made, or it holds the launcher's settings already.</summary>
    public static bool CanBeLauncherFolder(string dir)
    {
        try
        {
            if (!NonEmptyDir(dir)) return true;
            if (new[] { "settings.json", "accounts.dat", "storage.json" }.Any(f => File.Exists(Path.Combine(dir, f)))) return true;
            var known = LauncherFiles.Concat(AllSubfolders).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return Directory.EnumerateFileSystemEntries(dir).All(e => known.Contains(Path.GetFileName(e)));
        }
        catch { return false; }
    }

    public static readonly string[] InstancesSubfolders = ["instances", "servers"];
    public static readonly string[] GameDataSubfolders = ["meta", "java", "cache"];
    public static string[] AllSubfolders => [.. InstancesSubfolders, .. GameDataSubfolders];

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public class Config
    {
        public string? InstancesDir { get; set; }
        public string? GameDataDir { get; set; }
    }

    public static Config Load()
    {
        try { return File.Exists(ConfigFile) ? JsonSerializer.Deserialize<Config>(File.ReadAllText(ConfigFile), Json) ?? new() : new(); }
        catch { return new(); }
    }

    public static string InstancesDir => Load().InstancesDir is { Length: > 0 } d ? d : InstallerCore.UserDataDir;
    public static string GameDataDir => Load().GameDataDir is { Length: > 0 } d ? d : InstallerCore.UserDataDir;

    /// <summary>Points instances and game files to the given folders (the launcher's data folder means "default").</summary>
    public static void Save(string instancesDir, string gameDataDir)
    {
        static string? Value(string dir) => SamePath(dir, InstallerCore.UserDataDir) ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir));
        var cfg = new Config { InstancesDir = Value(instancesDir), GameDataDir = Value(gameDataDir) };
        if (cfg.InstancesDir == null && cfg.GameDataDir == null && !File.Exists(ConfigFile)) return;
        Directory.CreateDirectory(InstallerCore.UserDataDir);
        File.WriteAllText(ConfigFile, JsonSerializer.Serialize(cfg, Json));
    }

    // ---- Data kept from an earlier install ----

    private static readonly string[] SettingsEntries = ["settings.json", "accounts.dat", "skins"];

    /// <summary>Settings, accounts or skins from an earlier install. They always live in the launcher's data folder.</summary>
    public static bool HasSettings() => SettingsEntries.Any(s =>
        File.Exists(Path.Combine(InstallerCore.UserDataDir, s)) || NonEmptyDir(Path.Combine(InstallerCore.UserDataDir, s)));

    /// <summary>Anything a partial uninstall can leave behind is still there.</summary>
    public static bool HasExistingData() => HasSettings() || DataFolders().Any(HasPyroData);

    /// <summary>The folder to suggest when connecting: where the earlier install kept its instances, or else its game files.</summary>
    public static string ExistingDataDir =>
        !Has(InstancesDir, InstancesSubfolders) && Has(GameDataDir, GameDataSubfolders) ? GameDataDir : InstancesDir;

    /// <summary>
    /// Where instances and game files will be when the launcher is connected to the data in <paramref name="dir"/>.
    /// The suggested folder keeps storage.json as it is (the two may be separate folders). For another folder, each of the two
    /// moves there unless only the currently configured folder has it.
    /// </summary>
    public static (string Instances, string GameData) Connect(string dir)
    {
        if (SamePath(dir, ExistingDataDir)) return (InstancesDir, GameDataDir);
        string Pick(string current, string[] subs) => Has(dir, subs) || !Has(current, subs) ? dir : current;
        return (Pick(InstancesDir, InstancesSubfolders), Pick(GameDataDir, GameDataSubfolders));
    }

    /// <summary>There is something to connect to in <paramref name="dir"/>. Kept settings alone count for the folder they already use.</summary>
    public static bool CanConnect(string dir) =>
        HasPyroData(dir) || (HasSettings() && (SamePath(dir, InstallerCore.UserDataDir) || SamePath(dir, ExistingDataDir)));

    /// <summary>Accepts a folder near the data: the one holding a "PyroLauncher" folder, or one of the storage subfolders itself.</summary>
    public static string FindDataDir(string picked)
    {
        if (HasPyroData(picked)) return picked;
        var child = Path.Combine(picked, InstallerCore.AppName);
        if (HasPyroData(child)) return child;
        if (AllSubfolders.Contains(Path.GetFileName(picked), StringComparer.OrdinalIgnoreCase)
            && Path.GetDirectoryName(picked) is { } parent && HasPyroData(parent)) return parent;
        return picked;
    }

    private static bool Has(string dir, string[] subfolders) => subfolders.Any(s => NonEmptyDir(Path.Combine(dir, s)));

    /// <summary>Number of instances / server packs (folders) in a storage subfolder.</summary>
    public static int CountFolders(string dir)
    {
        try { return Directory.Exists(dir) ? Directory.GetDirectories(dir).Length : 0; }
        catch { return 0; }
    }

    /// <summary>Every folder that may hold instances or game files (custom locations and the default), without duplicates.</summary>
    public static IEnumerable<string> DataFolders() =>
        new[] { InstancesDir, GameDataDir, InstallerCore.UserDataDir }.DistinctBy(p => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)).ToLowerInvariant());

    public static bool NonEmptyDir(string dir)
    {
        try { return Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Any(); }
        catch { return false; }
    }

    public static bool SamePath(string a, string b)
    {
        try
        {
            return string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)),
                StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    public static bool IsInside(string child, string parent)
    {
        var c = Path.TrimEndingDirectorySeparator(Path.GetFullPath(child)) + '\\';
        var p = Path.TrimEndingDirectorySeparator(Path.GetFullPath(parent)) + '\\';
        return c.StartsWith(p, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Folders the setup must never empty: picking one of them, or a folder that contains one, is refused.</summary>
    private static IEnumerable<string> Protected()
    {
        foreach (var sf in new[]
                 {
                     Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.Desktop, Environment.SpecialFolder.DesktopDirectory,
                     Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyMusic,
                     Environment.SpecialFolder.MyVideos, Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData,
                     Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
                     Environment.SpecialFolder.Windows, Environment.SpecialFolder.System, Environment.SpecialFolder.Programs,
                 })
        {
            var p = Environment.GetFolderPath(sf);
            if (!string.IsNullOrEmpty(p)) yield return p;
        }
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs");
        yield return Path.GetTempPath();
    }

    /// <summary>Common checks for the install folder and the data folder. Returns an error text or null.</summary>
    public static string? ValidateFolder(string full)
    {
        if (Path.GetPathRoot(full) is { } root && SamePath(full, root)) return Loc.T("Pick a folder, not the root of a drive.");
        foreach (var p in Protected())
            if (IsInside(p, full)) return Loc.F("{0} is a system or personal folder. Make a new folder for PyroLauncher instead.", full);
        if (File.Exists(full)) return Loc.T("A file with that name already exists.");
        return null;
    }

    /// <summary>Checks a settings or data folder. Either may be the same folder as the other or as the program's.</summary>
    public static string? ValidateStorageFolder(string full) =>
        SamePath(full, InstallerCore.DefaultUserDataDir) || SamePath(full, InstallerCore.UserDataDir) ? null : ValidateFolder(full);

    /// <summary>Everything in the given folders, which a fresh start deletes. An entry inside another one is listed once,
    /// and the running setup is left out.</summary>
    public static List<string> FoundEntries(params string[] folders)
    {
        return WithoutNested(folders.Where(Directory.Exists).SelectMany(Directory.EnumerateFileSystemEntries)
            .Where(e => Environment.ProcessPath is not { } self || !SamePath(e, self)));
    }

    /// <summary>The paths without duplicates and without those inside another one of them.</summary>
    public static List<string> WithoutNested(IEnumerable<string> paths)
    {
        var all = paths.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return all.Where(e => !all.Any(other => !SamePath(e, other) && IsInside(e, other))).ToList();
    }

    /// <summary>The folder has PyroLauncher storage subfolders with something in them (e.g. data kept from an earlier install).</summary>
    public static bool HasPyroData(string dir) => AllSubfolders.Any(s => NonEmptyDir(Path.Combine(dir, s)));

    public static (int Files, long Bytes) Measure(IEnumerable<string> entries)
    {
        int files = 0; long bytes = 0;
        var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var e in entries)
        {
            try
            {
                if (File.Exists(e)) { files++; bytes += new FileInfo(e).Length; continue; }
                foreach (var f in new DirectoryInfo(e).EnumerateFiles("*", opts)) { files++; bytes += f.Length; }
            }
            catch { }
        }
        return (files, bytes);
    }

    public static string FormatBytes(long b) => b switch
    {
        >= 1L << 30 => Loc.F("{0:0.00} GB", b / (double)(1L << 30)),
        >= 1L << 20 => Loc.F("{0:0.0} MB", b / (double)(1L << 20)),
        >= 1L << 10 => Loc.F("{0:0} KB", b / 1024.0),
        _ => $"{b} B",
    };
}
