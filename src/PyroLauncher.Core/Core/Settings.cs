namespace PyroLauncher.Core;

/// <summary>Minecraft game settings. In launcher settings every value is set; on an instance, null means "use the global default".</summary>
public class GameSettings
{
    public string? JavaPath { get; set; }
    public int? MinMemoryMb { get; set; }
    public int? MaxMemoryMb { get; set; }
    public string? JvmArgs { get; set; }
    public int? WindowWidth { get; set; }
    public int? WindowHeight { get; set; }
    public bool? Fullscreen { get; set; }

    public static GameSettings Defaults() => new()
    {
        JavaPath = null,
        MinMemoryMb = 512,
        MaxMemoryMb = 4096,
        JvmArgs = "-XX:+UseG1GC -XX:+UnlockExperimentalVMOptions -XX:G1NewSizePercent=20 -XX:G1ReservePercent=20 -XX:MaxGCPauseMillis=50 -XX:G1HeapRegionSize=32M",
        WindowWidth = 854,
        WindowHeight = 480,
        Fullscreen = false,
    };

    /// <summary>Returns a fully populated copy where this object's non-null values override <paramref name="defaults"/>.</summary>
    public GameSettings Over(GameSettings defaults)
    {
        var d = Defaults();
        return new GameSettings
        {
            JavaPath = NotEmpty(JavaPath) ?? NotEmpty(defaults.JavaPath),
            MinMemoryMb = MinMemoryMb ?? defaults.MinMemoryMb ?? d.MinMemoryMb,
            MaxMemoryMb = MaxMemoryMb ?? defaults.MaxMemoryMb ?? d.MaxMemoryMb,
            JvmArgs = JvmArgs ?? defaults.JvmArgs ?? "",
            WindowWidth = WindowWidth ?? defaults.WindowWidth ?? d.WindowWidth,
            WindowHeight = WindowHeight ?? defaults.WindowHeight ?? d.WindowHeight,
            Fullscreen = Fullscreen ?? defaults.Fullscreen ?? false,
        };
    }

    private static string? NotEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;
}

public enum LaunchBehavior { KeepOpen, Minimize, Close }
public enum ContentListStyle { List, Grid }
/// <summary>How the sections of the Settings, instance and server pack pages are switched.</summary>
public enum SectionMenuStyle { TopBar, SideList }

public class LauncherSettings
{
    public GameSettings Game { get; set; } = GameSettings.Defaults();
    public string CurseForgeApiKey { get; set; } = "";
    public int ConcurrentDownloads { get; set; } = 12;
    public bool ShowSnapshots { get; set; }
    public List<string> Categories { get; set; } = [];
    public string? SelectedAccountId { get; set; }

    /// <summary>UI language: "auto", "en" or "ru".</summary>
    public string Language { get; set; } = "auto";

    /// <summary>True only on a fresh install (no settings file existed) until the welcome screens are finished.
    /// Updates and repairs keep the settings file, so they never show onboarding.</summary>
    public bool OnboardingPending { get; set; }

    /// <summary>Id of the active theme (see ThemeManager).</summary>
    public string ThemeId { get; set; } = "builtin:dark";

    /// <summary>Unlocks offline accounts and other developer options.</summary>
    public bool DeveloperMode { get; set; }

    public LaunchBehavior OnLaunch { get; set; } = LaunchBehavior.Minimize;
    /// <summary>Separate game console window on launch / crash. When off, logs are only on the Logs tab.</summary>
    public bool OpenConsoleOnLaunch { get; set; } = true;
    /// <summary>Open the launcher window maximized (windowed fullscreen).</summary>
    public bool StartFullscreen { get; set; }
    /// <summary>Draws the whole launcher smaller so every page fits on small laptop screens.</summary>
    public bool CompactMode { get; set; }
    /// <summary>Keeps the sidebar as icons only instead of opening it out with labels on hover.</summary>
    public bool SidebarAlwaysCollapsed { get; set; }

    /// <summary>Compact mode only supports the top bar and row layouts: the side list and grids need more room.</summary>
    public void UseCompactLayouts()
    {
        MenuStyle = SectionMenuStyle.TopBar;
        ContentListStyle = DiscoverStyle = ServerListStyle = ContentListStyle.List;
    }
    public NotificationSettings Notifications { get; set; } = new();
    public ContentListStyle ContentListStyle { get; set; } = ContentListStyle.List;
    public SectionMenuStyle MenuStyle { get; set; } = SectionMenuStyle.TopBar;
    public ContentListStyle DiscoverStyle { get; set; } = ContentListStyle.List;
    public ContentListStyle ServerListStyle { get; set; } = ContentListStyle.List;
    /// <summary>Remember when mods / resource packs / shaders were added or updated in an instance or server pack, show those
    /// dates and allow filtering by them. Release dates from Modrinth / CurseForge are shown either way.</summary>
    public bool TrackContentDates { get; set; } = true;
    /// <summary>Show the note on the Versions tab that every saved version takes disk space until it is deleted.</summary>
    public bool ShowVersionStorageHint { get; set; } = true;
    /// <summary>Where resizable splits (version list vs changelog) were left: share of the top part, by split name.</summary>
    public Dictionary<string, double> SplitRatios { get; set; } = [];
    /// <summary>Server console page: the "Online now" list is folded into a narrow strip so the console gets the width.</summary>
    public bool ServerPlayersCollapsed { get; set; }

    /// <summary>Content presets (Settings → Presets).</summary>
    public List<Content.ContentPreset> Presets { get; set; } = [];

    public string? ExportFolder { get; set; }
    public string? ExportAuthor { get; set; }

    /// <summary>Settings → Storage: show the size of every instance below the usage bar.</summary>
    public bool ShowStorageBreakdown { get; set; }
    /// <summary>Settings → Storage: show what the launcher keeps on each disk.</summary>
    public bool ShowStorageByDisk { get; set; }
    /// <summary>Settings → Storage: delete this kind of download once an install has finished (see DownloadCache).</summary>
    public bool AutoDeleteInstallers { get; set; }
    public bool AutoDeleteModpacks { get; set; }
    public bool AutoDeleteImages { get; set; }

    /// <summary>Playtime of deleted instances, so the total never goes down.</summary>
    public long DeletedPlaytimeSeconds { get; set; }
    /// <summary>"key=value" lines applied to the server.properties of every new server pack.</summary>
    public string ServerPropertiesDefaults { get; set; } = "";

    /// <summary>LAN page (internet play that looks like LAN to Minecraft).</summary>
    public LanSettings Lan { get; set; } = new();

    /// <summary>Settings → Sounds.</summary>
    public SoundSettings Sounds { get; set; } = new();

    /// <summary>Settings → Keybinds: shortcuts changed from their defaults, by action id (see Keybinds). Empty means no shortcut.</summary>
    public Dictionary<string, string> Keybinds { get; set; } = [];

    /// <summary>Global search: ids of the entries opened last, newest first.</summary>
    public List<string> SearchRecent { get; set; } = [];
}

public class SoundSettings
{
    /// <summary>Off by default: the launcher stays silent until the user turns sounds on.</summary>
    public bool Enabled { get; set; }
    /// <summary>0-100, applied on top of each event's own volume.</summary>
    public int MasterVolume { get; set; } = 60;
    /// <summary>Choice per event, keyed by the event's name in lower case.</summary>
    public Dictionary<string, SoundChoice> Events { get; set; } = [];
    /// <summary>The user's own sounds; any event can use any of them.</summary>
    public List<CustomSound> Library { get; set; } = [];
    public List<UserSoundPack> Packs { get; set; } = [];
    /// <summary>The user pack the event choices belong to, so changes to them are saved into it.</summary>
    public string? ActivePackId { get; set; }
    /// <summary>The built-in pack in use when no user pack is; volume changes are remembered for it.</summary>
    public string? BuiltInId { get; set; }
    /// <summary>Event volumes of each built-in pack (user packs keep their own).</summary>
    public Dictionary<string, Dictionary<string, int>> BuiltInVolumes { get; set; } = [];
}

public class SoundChoice
{
    /// <summary>Off silences this event only.</summary>
    public bool Enabled { get; set; } = true;
    /// <summary>Id of a built-in pack, or "custom:&lt;id&gt;" for a sound from the library.</summary>
    public string Pack { get; set; } = "soft";
    public int Volume { get; set; } = 100;
    // Up to 2.0.1 each event had its own single upload; SoundService.Migrate moves those into the library.
    public string? CustomFile { get; set; }
    public string? CustomName { get; set; }
}

public class CustomSound
{
    public string Id { get; set; } = "";
    /// <summary>File name inside &lt;data&gt;/sounds.</summary>
    public string File { get; set; } = "";
    /// <summary>Name the file had when it was added.</summary>
    public string Name { get; set; } = "";
}

/// <summary>A pack the user made: the sound and volume of each event.</summary>
public class UserSoundPack
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public Dictionary<string, PackSound> Events { get; set; } = [];
}

public class PackSound
{
    public string Pack { get; set; } = "soft";
    public int Volume { get; set; } = 100;
}

public class LanBan
{
    public string Ip { get; set; } = "";
    /// <summary>Name the player had when banned (just a reminder; the ban is by IP).</summary>
    public string? Name { get; set; }
    public DateTimeOffset BannedAt { get; set; }
}

/// <summary>Notifications shown by the operating system while the launcher window is not focused.</summary>
public class NotificationSettings
{
    /// <summary>Off by default: in-app toasts are always shown, OS notifications only when turned on.</summary>
    public bool System { get; set; }
    /// <summary>An instance or modpack finished installing or importing.</summary>
    public bool Installs { get; set; } = true;
    /// <summary>Players joining, leaving or timing out of a hosted LAN lobby.</summary>
    public bool Lobby { get; set; } = true;
    /// <summary>Game crashes, launcher updates and other events.</summary>
    public bool Other { get; set; } = true;
}

public class LanSettings
{
    /// <summary>Off by default: no lobby port is opened and nothing is contacted until the user turns LAN on.</summary>
    public bool Enabled { get; set; }
    public int Port { get; set; } = 25570;
    /// <summary>Ask the router to forward the lobby port (UPnP) while hosting.</summary>
    public bool UseUpnp { get; set; } = true;
    /// <summary>Put this computer's IPv6 addresses in invite codes.</summary>
    public bool UseIPv6 { get; set; } = true;
    /// <summary>Also accept players through UDP hole punching (no port forwarding needed on either side).</summary>
    public bool HolePunching { get; set; }
    /// <summary>Host identity key (PKCS#8, DPAPI-protected, base64). Its fingerprint goes into invite codes.</summary>
    public string? ProtectedHostKey { get; set; }
    public string? LobbyName { get; set; }
    public int MaxPlayers { get; set; } = 8;
    /// <summary>Lobby password from the last hosted lobby, DPAPI-protected (base64), so the same lobby can be hosted again.</summary>
    public string? ProtectedPassword { get; set; }
    public string? LastJoinCode { get; set; }
    /// <summary>The IP disclaimer was agreed to once; later it can be skipped without the countdown.</summary>
    public bool DisclaimerAccepted { get; set; }
    /// <summary>Host: show a message when a player joins, leaves or times out.</summary>
    public bool NotifyPlayers { get; set; } = true;
    public List<LanBan> Bans { get; set; } = [];
}

public static class SettingsService
{
    public static LauncherSettings Current { get; private set; } = new();

    /// <summary>Raised when an appearance/behaviour setting changes so open pages can update live.</summary>
    public static event Action? AppearanceChanged;
    public static void NotifyAppearance() => AppearanceChanged?.Invoke();

    public static void Load()
    {
        var fresh = !File.Exists(AppPaths.SettingsFile);
        Current = JsonUtil.Load<LauncherSettings>(AppPaths.SettingsFile) ?? new LauncherSettings();
        if (fresh) Current.OnboardingPending = true;
        Current.Game ??= GameSettings.Defaults();
        Current.Presets ??= [];
        Current.SplitRatios ??= [];
        Current.Lan ??= new LanSettings();
        Current.Lan.Bans ??= [];
        Current.Sounds ??= new SoundSettings();
        Current.Sounds.Events ??= [];
        Current.Sounds.Library ??= [];
        Current.Sounds.Packs ??= [];
        Current.Sounds.BuiltInVolumes ??= [];
        Current.Keybinds ??= [];
        if (Current.CompactMode) Current.UseCompactLayouts();
        PyroLauncher.UI.SoundService.Migrate();
        Downloader.Concurrency = Current.ConcurrentDownloads;
    }

    public static void Save()
    {
        Downloader.Concurrency = Current.ConcurrentDownloads;
        try { JsonUtil.Save(AppPaths.SettingsFile, Current); }
        catch (Exception ex) { Log.Error("Saving settings failed", ex); }
    }
}
