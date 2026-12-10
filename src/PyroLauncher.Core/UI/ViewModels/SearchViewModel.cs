using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PyroLauncher.Accounts;
using PyroLauncher.Content;
using PyroLauncher.Core;
using PyroLauncher.Instances;
using PyroLauncher.Servers;

namespace PyroLauncher.UI.ViewModels;

public enum SearchKind { Page, Action, Instance, ServerPack, Setting, Theme, Preset, Account }

/// <summary>One thing the global search can find and open.</summary>
public sealed class SearchEntry
{
    public required string Id { get; init; }
    public required SearchKind Kind { get; init; }
    public required string Title { get; init; }
    public string? Subtitle { get; init; }
    /// <summary>Segoe glyph, shown when there is no <see cref="Icon"/>.</summary>
    public string Glyph { get; init; } = "";
    /// <summary>Picture of an instance or server pack.</summary>
    public object? Icon { get; init; }
    /// <summary>The shortcut that does the same, as display text.</summary>
    public string? Gesture { get; init; }
    /// <summary>Extra words that find the entry (English, so they work in every UI language).</summary>
    public string? Keywords { get; init; }
    /// <summary>Sub-pages of an instance or server pack: listed after the main entries.</summary>
    public bool Secondary { get; init; }
    public required Action Run { get; init; }

    public bool HasIcon => Icon != null;
    public bool HasGesture => !string.IsNullOrEmpty(Gesture);
    public string KindText => SearchViewModel.KindName(Kind);

    private string? _titleKey, _extraKey;
    internal string TitleKey => _titleKey ??= SearchViewModel.Fold(Title);
    internal string ExtraKey => _extraKey ??= SearchViewModel.Fold($"{Subtitle} {Keywords} {KindText}");
}

/// <summary>
/// Global search (Ctrl+T or the header button): pages, actions, instances, server packs, settings, themes, presets and accounts.
/// The list is built when the search opens and dropped when it closes, and matching is a plain scan, so typing costs no
/// allocations beyond the result list.
/// </summary>
public partial class SearchViewModel : ObservableObject
{
    private const int MaxResults = 50;
    private const int MaxRecent = 8;
    private const int MinFuzzyPerChar = 14;
    /// <summary>Scores from this up mean the query text itself was found (see <see cref="Score"/>).</summary>
    private const int DirectMatch = 460;
    /// <summary>Temporarily marks letters-in-order matches while sorting them out.</summary>
    private const int FuzzyFlag = 100_000;

    public ObservableCollection<SearchEntry> Results { get; } = [];

    [ObservableProperty] private bool _isOpen;
    [ObservableProperty] private string _query = "";
    /// <summary>all, instances, servers, actions or settings.</summary>
    [ObservableProperty] private string _scope = "all";
    [ObservableProperty] private int _selectedIndex = -1;
    /// <summary>The query followed by the rest of the selected title, drawn faintly behind the typed text. Tab accepts it.</summary>
    [ObservableProperty] private string _ghostText = "";

    public static readonly string[] Scopes = ["all", "instances", "servers", "actions", "settings"];

    private List<SearchEntry>? _entries;
    private bool _resetting;
    private static List<SearchEntry>? _static;

    public SearchViewModel()
    {
        Loc.Changed += () => _static = null;
        Keybinds.Changed += () =>
        {
            _static = null;
            OnPropertyChanged(nameof(GestureText));
            OnPropertyChanged(nameof(HasGesture));
            OnPropertyChanged(nameof(ButtonTip));
        };
    }

    public string GestureText => Keybinds.Display(Keybinds.Get(Keybinds.Search));
    public bool HasGesture => Keybinds.Get(Keybinds.Search).Length > 0;
    public string ButtonTip => HasGesture ? $"{L.T("Search")} ({GestureText})" : L.T("Search");
    public bool IsEmpty => Results.Count == 0;
    public SearchEntry? Selected => SelectedIndex >= 0 && SelectedIndex < Results.Count ? Results[SelectedIndex] : null;

    partial void OnQueryChanged(string value) => Refresh();
    partial void OnScopeChanged(string value) => Refresh();
    partial void OnSelectedIndexChanged(int value) => UpdateGhost();

    [RelayCommand]
    public void Toggle()
    {
        if (IsOpen) Close();
        else Open();
    }

    public void Open()
    {
        _entries = Build();
        _resetting = true;
        Query = "";
        Scope = "all";
        _resetting = false;
        Refresh();
        IsOpen = true;
    }

    [RelayCommand]
    public void Close()
    {
        if (!IsOpen) return;
        IsOpen = false;
        _entries = null;
        Results.Clear();
        SelectedIndex = -1;
        GhostText = "";
        OnPropertyChanged(nameof(IsEmpty));
    }

    [RelayCommand]
    private void SetScope(string scope) => Scope = scope;

    /// <summary>Moves to the next (or previous) scope, wrapping around.</summary>
    public void CycleScope(int step)
    {
        var i = Array.IndexOf(Scopes, Scope);
        Scope = Scopes[((i < 0 ? 0 : i) + step + Scopes.Length) % Scopes.Length];
    }

    public void Move(int step)
    {
        if (Results.Count == 0) return;
        SelectedIndex = Math.Clamp(SelectedIndex + step, 0, Results.Count - 1);
    }

    public void MoveToEdge(bool end)
    {
        if (Results.Count > 0) SelectedIndex = end ? Results.Count - 1 : 0;
    }

    /// <summary>Fills in the rest of the selected title. False when there is nothing to complete.</summary>
    public bool Complete()
    {
        if (GhostText.Length <= Query.Length) return false;
        Query = GhostText;
        return true;
    }

    [RelayCommand]
    public void RunSelected()
    {
        if (Selected is { } e) Run(e);
    }

    [RelayCommand]
    public void Run(SearchEntry entry)
    {
        Close();
        if (!entry.Id.StartsWith("discover:")) Remember(entry.Id);
        try { entry.Run(); }
        catch (Exception ex)
        {
            Log.Error($"Search action {entry.Id} failed", ex);
            Dialogs.Toast(ex.Message, true);
        }
    }

    private static void Remember(string id)
    {
        var recent = SettingsService.Current.SearchRecent;
        recent.Remove(id);
        recent.Insert(0, id);
        if (recent.Count > MaxRecent) recent.RemoveRange(MaxRecent, recent.Count - MaxRecent);
        SettingsService.Save();
    }

    private void Refresh()
    {
        if (_entries == null || _resetting) return;
        var previous = Selected;
        var q = Fold(Query.Trim());
        var list = q.Length == 0 ? Suggestions() : Match(q);
        Results.Clear();
        foreach (var e in list) Results.Add(e);
        if (q.Length > 0 && Scope is "all" or "actions")
            Results.Add(DiscoverEntry(Query.Trim()));
        OnPropertyChanged(nameof(IsEmpty));
        // Keep the highlighted row while scrolling through the same results, otherwise start at the best match.
        var keep = previous != null && q.Length == 0 ? Results.IndexOf(previous) : -1;
        SelectedIndex = Results.Count == 0 ? -1 : Math.Max(keep, 0);
        UpdateGhost();
    }

    /// <summary>Recently opened entries, then the pages and the most common actions.</summary>
    private List<SearchEntry> Suggestions()
    {
        var byId = new Dictionary<string, SearchEntry>();
        foreach (var e in _entries!) byId.TryAdd(e.Id, e);
        var list = new List<SearchEntry>();
        foreach (var id in SettingsService.Current.SearchRecent)
            if (byId.TryGetValue(id, out var e) && InScope(e)) list.Add(e);
        foreach (var e in _entries!)
        {
            if (list.Count >= 12) break;
            if (e.Secondary || !InScope(e) || list.Contains(e)) continue;
            // Unfiltered, an empty query shows the pages and actions; a scope shows everything in it.
            if (Scope == "all" && e.Kind is not (SearchKind.Page or SearchKind.Action)) continue;
            list.Add(e);
        }
        return list;
    }

    private List<SearchEntry> Match(string q)
    {
        var tokens = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var recent = SettingsService.Current.SearchRecent;
        var scored = new List<(int Score, int Order, SearchEntry Entry)>();
        var direct = 0;
        for (var i = 0; i < _entries!.Count; i++)
        {
            var e = _entries[i];
            if (!InScope(e)) continue;
            var score = ScoreEntry(e, q, tokens);
            if (score <= 0) continue;
            if (score >= DirectMatch) direct++;
            else score -= FuzzyFlag;
            score += KindBoost(e);
            var r = recent.IndexOf(e.Id);
            if (r >= 0) score += 60 - r * 6;
            scored.Add((score, i, e));
        }
        // Letters-in-order matches only fill in when the text itself is found in few places.
        if (direct >= 3) scored.RemoveAll(s => s.Score < -FuzzyFlag / 2);
        else for (var i = 0; i < scored.Count; i++)
            if (scored[i].Score < -FuzzyFlag / 2) scored[i] = (scored[i].Score + FuzzyFlag, scored[i].Order, scored[i].Entry);
        scored.Sort((a, b) => a.Score != b.Score ? b.Score.CompareTo(a.Score) : a.Order.CompareTo(b.Order));
        var list = new List<SearchEntry>(Math.Min(scored.Count, MaxResults));
        for (var i = 0; i < scored.Count && i < MaxResults; i++) list.Add(scored[i].Entry);
        return list;
    }

    /// <summary>Every word of the query has to match the title or the extra words; matches in the title count more.</summary>
    private static int ScoreEntry(SearchEntry e, string q, string[] tokens)
    {
        var whole = Score(e.TitleKey, q);
        if (tokens.Length <= 1) return Math.Max(whole, Score(e.ExtraKey, q) * 6 / 10);
        var sum = 0;
        foreach (var t in tokens)
        {
            var s = Math.Max(Score(e.TitleKey, t), Score(e.ExtraKey, t) * 6 / 10);
            if (s <= 0) return whole;
            sum += s;
        }
        return Math.Max(whole, sum / tokens.Length);
    }

    private static int KindBoost(SearchEntry e) => e.Secondary ? -150 : e.Kind switch
    {
        SearchKind.Instance => 40,
        SearchKind.ServerPack => 35,
        SearchKind.Page => 30,
        SearchKind.Action => 20,
        _ => 0,
    };

    /// <summary>
    /// How well <paramref name="q"/> matches <paramref name="text"/> (both folded): whole text, start of the text, start of a
    /// word, anywhere, then the letters in order (so "ni" finds "New instance"). 0 means no match.
    /// </summary>
    internal static int Score(string text, string q)
    {
        if (q.Length == 0 || q.Length > text.Length) return 0;
        var extra = Math.Min(text.Length - q.Length, 50);
        var idx = text.IndexOf(q, StringComparison.Ordinal);
        if (idx == 0) return extra == 0 ? 1000 : 900 - extra;
        if (idx > 0)
        {
            var best = 500;
            for (; idx > 0; idx = text.IndexOf(q, idx + 1, StringComparison.Ordinal))
                if (IsWordStart(text, idx)) { best = 700; break; }
            return best - extra / 2;
        }
        if (q.Length < 2) return 0;
        int score = 0, at = 0, run = 0;
        foreach (var c in q)
        {
            if (c == ' ') continue;
            var found = text.IndexOf(c, at);
            if (found < 0) return 0;
            run = found == at && at > 0 ? run + 1 : 0;
            score += 10 + run * 15 + (IsWordStart(text, found) ? 25 : 0) - Math.Min(found - at, 10);
            at = found + 1;
        }
        return score >= q.Length * MinFuzzyPerChar ? Math.Min(score, 450) : 0;
    }

    private static bool IsWordStart(string text, int i) => i == 0 || !char.IsLetterOrDigit(text[i - 1]);

    /// <summary>Lower case, with ё read as е, so matching needs no culture rules.</summary>
    internal static string Fold(string s)
    {
        var chars = s.ToLowerInvariant().ToCharArray();
        for (var i = 0; i < chars.Length; i++)
            if (chars[i] == 'ё') chars[i] = 'е';
        return new string(chars);
    }

    private void UpdateGhost()
    {
        var q = Query;
        GhostText = q.Length > 0 && q.TrimStart().Length == q.Length && Selected is { } e && !e.Id.StartsWith("discover:")
                    && e.Title.Length > q.Length && e.Title.StartsWith(q, StringComparison.OrdinalIgnoreCase)
            ? q + e.Title[q.Length..]
            : "";
    }

    private bool InScope(SearchEntry e) => Scope switch
    {
        "instances" => e.Kind == SearchKind.Instance,
        "servers" => e.Kind == SearchKind.ServerPack,
        "actions" => e.Kind is SearchKind.Action or SearchKind.Page or SearchKind.Account,
        "settings" => e.Kind is SearchKind.Setting or SearchKind.Theme or SearchKind.Preset,
        _ => true,
    };

    public static string KindName(SearchKind k) => k switch
    {
        SearchKind.Page => L.T("Page"),
        SearchKind.Action => L.T("Action"),
        SearchKind.Instance => L.T("Instance"),
        SearchKind.ServerPack => L.T("Server pack"),
        SearchKind.Setting => L.T("Setting"),
        SearchKind.Theme => L.T("Theme"),
        SearchKind.Preset => L.T("Preset"),
        SearchKind.Account => L.T("Account"),
        _ => "",
    };

    private static SearchEntry DiscoverEntry(string text) => new()
    {
        Id = "discover:" + text,
        Kind = SearchKind.Action,
        Title = L.F("Search Discover for “{0}”", text),
        Subtitle = L.T("Modpacks on Modrinth and CurseForge"),
        Glyph = "",
        Run = () => MainViewModel.Instance.SearchDiscover(text),
    };

    // ---- Index ----

    private static List<SearchEntry> Build()
    {
        var list = new List<SearchEntry>(256);
        list.AddRange(_static ??= BuildStatic());
        AddInstances(list);
        AddServerPacks(list);
        AddThemes(list);
        AddPresets(list);
        AddAccounts(list);
        return list;
    }

    private static string? GestureOf(string keybind) =>
        Keybinds.Get(keybind) is { Length: > 0 } g ? Keybinds.Display(g) : null;

    private static SearchEntry KeybindEntry(string id, SearchKind kind, string glyph, string? keywords) => new()
    {
        Id = "kb:" + id,
        Kind = kind,
        Title = Keybinds.Actions.First(a => a.Id == id).Title,
        Subtitle = Keybinds.Actions.First(a => a.Id == id).Description,
        Glyph = glyph,
        Gesture = GestureOf(id),
        Keywords = keywords,
        Run = () => Keybinds.Run(id),
    };

    private static List<SearchEntry> BuildStatic()
    {
        var list = new List<SearchEntry>
        {
            KeybindEntry("home", SearchKind.Page, "", "home instances library start"),
            KeybindEntry("serverpacks", SearchKind.Page, "", "servers server packs host"),
            KeybindEntry("discover", SearchKind.Page, "", "discover browse modpacks modrinth curseforge"),
            KeybindEntry("presets", SearchKind.Page, "", "presets mod lists"),
            KeybindEntry("downloads", SearchKind.Page, "", "downloads progress queue"),
            KeybindEntry("lan", SearchKind.Page, "", "lan lobby multiplayer friends"),
            KeybindEntry("settings", SearchKind.Page, "", "settings options preferences config"),
            KeybindEntry("newinstance", SearchKind.Action, "", "new create add instance profile"),
            KeybindEntry(Keybinds.Fullscreen, SearchKind.Action, "", "fullscreen maximize window"),
            new()
            {
                Id = "act:import", Kind = SearchKind.Action, Glyph = "",
                Title = L.T("Import from another launcher"),
                Subtitle = L.T("Copy instances from another launcher."),
                Keywords = "import migrate prism multimc modrinth curseforge atlauncher",
                Run = () => MainViewModel.Instance.Home.ImportFromLauncherCommand.Execute(null),
            },
            new()
            {
                Id = "act:newserverpack", Kind = SearchKind.Action, Glyph = "",
                Title = L.T("New server pack"),
                Subtitle = L.T("Create a Minecraft server from an instance or modpack."),
                Keywords = "new create add server pack host",
                Run = () => Dialogs.Show(new NewServerPackViewModel(null)),
            },
            new()
            {
                Id = "act:updates", Kind = SearchKind.Action, Glyph = "",
                Title = L.T("Check for updates"),
                Subtitle = L.T("See if a newer version of PyroLauncher is available."),
                Keywords = "update upgrade version release",
                Run = () => MainViewModel.Instance.OpenSettings("about", checkUpdates: true),
            },
            new()
            {
                Id = "act:datafolder", Kind = SearchKind.Action, Glyph = "",
                Title = L.T("Open data folder"),
                Subtitle = AppPaths.Root,
                Keywords = "folder files explorer directory data",
                Run = () => Dialogs.OpenPath(AppPaths.Root),
            },
        };

        string[][] sections =
        [
            ["launcher", "Launcher", "", "general services"],
            ["appearance", "Appearance", "", "look layout language"],
            ["themes", "Themes", "", "theme colors background style"],
            ["sounds", "Sounds", "", "audio volume sfx"],
            ["keybinds", "Keybinds", "", "shortcuts hotkeys keyboard keys"],
            ["minecraft", "Minecraft (all instances)", "", "game defaults java memory"],
            ["storage", "Storage", "", "disk space cache folders"],
            ["about", "About", "", "version changelog credits"],
        ];
        var sectionNames = new Dictionary<string, string>();
        foreach (var s in sections)
        {
            var title = L.T(s[1]);
            sectionNames[s[0]] = title;
            var key = s[0];
            list.Add(new()
            {
                Id = "set:" + key, Kind = SearchKind.Setting, Glyph = s[2],
                Title = title, Subtitle = L.T("Settings"), Keywords = s[1] + " " + s[3],
                Run = () => MainViewModel.Instance.OpenSettings(key),
            });
        }

        // Rows of the settings page: section, title (as written in the page), extra words.
        string[][] rows =
        [
            ["launcher", "CurseForge API key", "token"],
            ["launcher", "Parallel downloads", "concurrent threads speed"],
            ["launcher", "Java runtimes", "jdk jre install adoptium"],
            ["launcher", "Developer mode", "debug offline"],
            ["appearance", "Launcher language", "language russian english locale"],
            ["appearance", "Compact mode", "small dense scale"],
            ["appearance", "Keep the sidebar collapsed", "menu navigation icons rail expand hover"],
            ["appearance", "Section menu", "tabs layout"],
            ["appearance", "Mod list style", "list grid"],
            ["appearance", "Discover layout", "list grid"],
            ["appearance", "Server list layout", "list grid"],
            ["appearance", "When the game starts", "launch minimize hide close"],
            ["appearance", "Open the launcher in fullscreen", "maximized start"],
            ["appearance", "Remember when content was added or updated", "dates"],
            ["appearance", "Separate game console window", "console log output"],
            ["appearance", "System notifications", "notify alerts toast"],
            ["themes", "Theme", "colors"],
            ["themes", "Font size", "text scale"],
            ["themes", "Side menu size", "sidebar scale"],
            ["themes", "Section menu size", "tabs scale"],
            ["themes", "Background image or video", "wallpaper backdrop animation"],
            ["themes", "Background transparency", "acrylic blur opacity"],
            ["themes", "Colors", "accent palette"],
            ["sounds", "Launcher sounds", "audio enable"],
            ["sounds", "Master volume", "loudness"],
            ["sounds", "Sound pack", "audio theme"],
            ["sounds", "Your sounds", "custom audio"],
            ["minecraft", "Maximum memory", "ram xmx allocation"],
            ["minecraft", "Minimum memory", "ram xms allocation"],
            ["minecraft", "Java executable", "java path jdk"],
            ["minecraft", "JVM arguments", "java flags args"],
            ["minecraft", "Window size", "resolution width height"],
            ["minecraft", "Start in fullscreen", "game fullscreen"],
            ["minecraft", "Default server.properties", "server properties"],
            ["storage", "Show storage by disk", "drive space"],
            ["storage", "Show space per instance", "size usage"],
            ["storage", "Downloaded files", "cache clear clean"],
            ["storage", "Instances folder", "path location"],
            ["storage", "Game files and cache folder", "path location libraries assets"],
            ["storage", "Changing storage folder", "move path location"],
            ["about", "Changelog", "release notes what's new"],
        ];
        foreach (var r in rows)
        {
            var key = r[0];
            list.Add(new()
            {
                Id = $"set:{key}:{r[1]}", Kind = SearchKind.Setting, Glyph = "",
                Title = L.T(r[1]), Subtitle = $"{L.T("Settings")} › {sectionNames[key]}", Keywords = r[1] + " " + r[2],
                Run = () => MainViewModel.Instance.OpenSettings(key),
            });
        }
        return list;
    }

    private static readonly (string Key, string Title, string Glyph)[] InstanceTabs =
    [
        ("modpack", "Modpack", ""),
        ("mods", "Mods", ""),
        ("resourcepacks", "Resource Packs", ""),
        ("shaders", "Shaders", ""),
        ("screenshots", "Screenshots", ""),
        ("servers", "Servers", ""),
        ("logs", "Logs", ""),
        ("settings", "Settings", ""),
    ];

    private static readonly (string Key, string Title, string Glyph)[] ServerTabs =
    [
        ("panel", "Panel", ""),
        ("mods", "Mods", ""),
        ("properties", "Properties", ""),
        ("players", "Players", ""),
        ("logs", "Logs", ""),
        ("settings", "Settings", ""),
    ];

    private static void AddInstances(List<SearchEntry> list)
    {
        foreach (var inst in InstanceManager.Instances)
        {
            var i = inst;
            var sub = i.Category is { Length: > 0 } c ? $"{i.VersionText} · {c}" : i.VersionText;
            list.Add(new()
            {
                Id = "inst:" + i.Id, Kind = SearchKind.Instance, Title = i.Name, Subtitle = sub,
                Icon = i.Icon, Glyph = "", Keywords = $"{i.LoaderText} {i.Config.MinecraftVersion}",
                Run = () => MainViewModel.Instance.OpenInstance(i),
            });
            list.Add(new()
            {
                Id = "play:" + i.Id, Kind = SearchKind.Action, Title = $"{i.PlayTip}: {i.Name}", Subtitle = sub,
                Glyph = i.PlayGlyph, Keywords = "play launch start run stop",
                Run = () => _ = LaunchService.PrimaryActionAsync(i),
            });
            foreach (var t in InstanceTabs)
            {
                if (t.Key == "modpack" && !i.IsModpack) continue;
                var key = t.Key;
                list.Add(new()
                {
                    Id = $"inst:{i.Id}:{key}", Kind = SearchKind.Instance, Title = $"{i.Name} › {L.T(t.Title)}", Subtitle = sub,
                    Glyph = t.Glyph, Keywords = t.Title, Secondary = true,
                    Run = () => MainViewModel.Instance.OpenInstance(i, key),
                });
            }
        }
    }

    private static void AddServerPacks(List<SearchEntry> list)
    {
        foreach (var pack in ServerPackManager.Packs)
        {
            var p = pack;
            list.Add(new()
            {
                Id = "pack:" + p.Id, Kind = SearchKind.ServerPack, Title = p.Name, Subtitle = p.VersionText,
                Icon = p.Icon, Glyph = "", Keywords = "server",
                Run = () => ServerService.Open(p),
            });
            var verb = p.IsStopping ? L.T("Kill") : p.IsRunning ? L.T("Stop") : p.IsInstalled ? L.T("Start") : L.T("Install");
            list.Add(new()
            {
                Id = "packrun:" + p.Id, Kind = SearchKind.Action, Title = $"{verb}: {p.Name}", Subtitle = p.VersionText,
                Glyph = p.IsRunning ? "" : "", Keywords = "server start stop run install",
                Run = () => _ = ServerService.ToggleAsync(p),
            });
            foreach (var t in ServerTabs)
            {
                var key = t.Key;
                list.Add(new()
                {
                    Id = $"pack:{p.Id}:{key}", Kind = SearchKind.ServerPack, Title = $"{p.Name} › {L.T(t.Title)}", Subtitle = p.VersionText,
                    Glyph = t.Glyph, Keywords = t.Title, Secondary = true,
                    Run = () => ServerService.Open(p, key),
                });
            }
        }
    }

    private static void AddThemes(List<SearchEntry> list)
    {
        foreach (var theme in ThemeManager.Themes)
        {
            var t = theme;
            list.Add(new()
            {
                Id = "theme:" + t.Id, Kind = SearchKind.Theme, Title = t.Name,
                Subtitle = t.IsActive ? L.T("Current theme") : L.T("Switch to this theme"),
                Glyph = "", Keywords = "theme colors",
                Run = () => ThemeManager.Switch(t),
            });
        }
    }

    private static void AddPresets(List<SearchEntry> list)
    {
        foreach (var preset in PresetService.All)
        {
            list.Add(new()
            {
                Id = "preset:" + preset.Name, Kind = SearchKind.Preset, Title = preset.Name, Subtitle = L.T("Presets"),
                Glyph = "", Keywords = "preset",
                Run = () => MainViewModel.Instance.Nav = "presets",
            });
        }
    }

    private static void AddAccounts(List<SearchEntry> list)
    {
        foreach (var account in AccountManager.Accounts)
        {
            if (account.IsSelected || !AccountManager.IsUsable(account)) continue;
            var a = account;
            list.Add(new()
            {
                Id = "account:" + a.Id, Kind = SearchKind.Account, Title = L.F("Switch to {0}", a.Username), Subtitle = L.T(a.TypeText),
                Glyph = "", Keywords = "account switch user login",
                Run = () => AccountManager.Select(a),
            });
        }
    }
}
