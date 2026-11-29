using System.IO;

namespace PyroLauncher.Core;

/// <summary>All on-disk locations used by the launcher. By default everything lives under %APPDATA%\PyroLauncher.</summary>
public static class AppPaths
{
    /// <summary>The launcher folder chosen in the Windows setup when it couldn't be reached at start-up; the default is used then.</summary>
    public static string? UnavailableRoot { get; private set; }

    /// <summary>Data root. The Windows setup can put it in another folder; PYROLAUNCHER_HOME overrides both
    /// (e.g. for a portable install).</summary>
    public static string Root { get; } =
        Environment.GetEnvironmentVariable("PYROLAUNCHER_HOME") is { Length: > 0 } custom
            ? Path.GetFullPath(custom)
            : ChosenRoot() ?? DefaultRoot();

    /// <summary>The folder the Windows setup recorded (keep in sync with PyroLauncher.Installer/Storage.cs).</summary>
    private static string? ChosenRoot()
    {
        if (!OperatingSystem.IsWindows()) return null;
        string? dir = null;
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\PyroByte\PyroLauncher");
            dir = key?.GetValue("LauncherDir") as string;
            if (string.IsNullOrWhiteSpace(dir) || !Path.IsPathFullyQualified(dir)) return null;
            return Directory.CreateDirectory(Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir))).FullName;
        }
        catch
        {
            // Not logged here: the log lives inside the root that is being resolved.
            UnavailableRoot = dir;
            return null;
        }
    }

    /// <summary>%APPDATA%\PyroLauncher on Windows, ~/Library/Application Support/PyroLauncher on macOS, $XDG_DATA_HOME (~/.local/share)/PyroLauncher on Linux.</summary>
    private static string DefaultRoot()
    {
        if (OperatingSystem.IsWindows())
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PyroLauncher");
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsMacOS())
            return Path.Combine(home, "Library", "Application Support", "PyroLauncher");
        var xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        return Path.Combine(string.IsNullOrEmpty(xdg) ? Path.Combine(home, ".local", "share") : xdg, "PyroLauncher");
    }

    // Instances and game files can live elsewhere (Settings → Storage); see StorageLocations.
    public static string Instances => Path.Combine(StorageLocations.Get(StorageRole.Instances), "instances");
    public static string ServerPacks => Path.Combine(StorageLocations.Get(StorageRole.Instances), "servers");

    /// <summary>Shared ".minecraft-like" directory: libraries, assets and version JSONs shared by all instances.</summary>
    public static string Meta => Path.Combine(StorageLocations.Get(StorageRole.GameData), "meta");
    public static string Libraries => Path.Combine(Meta, "libraries");
    public static string Assets => Path.Combine(Meta, "assets");
    public static string Versions => Path.Combine(Meta, "versions");

    public static string Java => Path.Combine(StorageLocations.Get(StorageRole.GameData), "java");
    public static string Cache => Path.Combine(StorageLocations.Get(StorageRole.GameData), "cache");
    public static string ImageCache => Path.Combine(Cache, "images");
    public static string WebViewData => Path.Combine(Cache, "webview2");
    public static string Logs => Path.Combine(Root, "logs");
    /// <summary>Saved skins for the profile page's skin library (PNG files plus skins.json).</summary>
    public static string Skins => Path.Combine(Root, "skins");
    public static string SettingsFile => Path.Combine(Root, "settings.json");
    public static string AccountsFile => Path.Combine(Root, "accounts.dat");

    public static void Ensure()
    {
        // A storage folder on a removed drive or deleted by hand: fall back to the default instead of failing at start-up.
        StorageLocations.EnsureReachable();
        foreach (var d in new[] { Root, Instances, Meta, Libraries, Assets, Versions, Java, Cache, ImageCache, Logs })
            Directory.CreateDirectory(d);
    }

    public static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = name.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray();
        var s = new string(chars).Trim('.', ' ');
        return string.IsNullOrWhiteSpace(s) ? "instance" : s;
    }
}
