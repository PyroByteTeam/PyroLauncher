using PyroLauncher.Core;
using PyroLauncher.UI.ViewModels;

namespace PyroLauncher.UI;

/// <summary>An action that can be started with a keyboard shortcut. <see cref="Default"/> uses Ctrl, which becomes Cmd on macOS.</summary>
public record KeybindAction(string Id, string Group, string Title, string Description, string Default);

/// <summary>
/// Launcher keyboard shortcuts. A gesture is stored as text: modifiers in the order Ctrl, Alt, Shift, Meta, then the
/// Avalonia key name, joined by "+" (for example "Ctrl+Shift+N", "F11"). An empty gesture means the action has no shortcut.
/// </summary>
public static class Keybinds
{
    public const string Fullscreen = "fullscreen";
    public const string Search = "search";

    /// <summary>Raised after a shortcut was changed, removed or reset.</summary>
    public static event Action? Changed;

    /// <summary>Set by the window: switches fullscreen when the action is started from elsewhere (the search).</summary>
    public static Action? ToggleFullscreen { get; set; }

    private static KeybindAction[]? _actions;

    static Keybinds() => Loc.Changed += () => _actions = null;

    /// <summary>Built on first use and again after a language change, so titles are in the UI language.</summary>
    public static KeybindAction[] Actions => _actions ??=
    [
        new(Search, "general", L.T("Search"), L.T("Find pages, instances, server packs, settings and actions."), "Ctrl+T"),
        new(Fullscreen, "general", L.T("Fullscreen"), L.T("Switch the launcher window between maximized and its normal size."), "F11"),
        new("newinstance", "general", L.T("New instance"), L.T("Open the window for creating an instance."), "Ctrl+N"),
        new("launch", "general", L.T("Play"), L.T("Launch the instance whose page is open."), "Ctrl+Enter"),
        new("back", "general", L.T("Go back"), L.T("Leave an instance, modpack or server pack page."), "Alt+Left"),
        new("home", "pages", L.T("Home"), L.T("Open the Home page."), "Ctrl+D1"),
        new("serverpacks", "pages", L.T("Server packs"), L.T("Open the Server packs page."), "Ctrl+D2"),
        new("discover", "pages", L.T("Discover"), L.T("Open the Discover page."), "Ctrl+D3"),
        new("profile", "pages", L.T("Profile"), L.T("Open the Profile page."), "Ctrl+D4"),
        new("presets", "pages", L.T("Presets"), L.T("Open the Presets page."), "Ctrl+D5"),
        new("downloads", "pages", L.T("Downloads"), L.T("Open the Downloads page."), "Ctrl+D6"),
        new("lan", "pages", L.T("LAN"), L.T("Open the LAN page."), "Ctrl+D7"),
        new("settings", "pages", L.T("Settings"), L.T("Open the Settings page."), "Ctrl+OemComma"),
    ];

    private static Dictionary<string, string> Overrides => SettingsService.Current.Keybinds;

    public static string DefaultOf(KeybindAction a) =>
        OperatingSystem.IsMacOS() && a.Default.StartsWith("Ctrl+") ? Normalize("Meta+" + a.Default[5..]) : a.Default;

    public static string Get(string id)
    {
        var a = Actions.First(x => x.Id == id);
        return Overrides.TryGetValue(id, out var g) ? g : DefaultOf(a);
    }

    public static bool IsDefault(string id) => !Overrides.ContainsKey(id);

    /// <summary>Saves <paramref name="gesture"/> for the action; an empty gesture removes its shortcut.</summary>
    public static void Set(string id, string gesture)
    {
        var a = Actions.First(x => x.Id == id);
        if (gesture == DefaultOf(a)) Overrides.Remove(id);
        else Overrides[id] = gesture;
        SettingsService.Save();
        Changed?.Invoke();
    }

    public static void Reset(string id)
    {
        Overrides.Remove(id);
        SettingsService.Save();
        Changed?.Invoke();
    }

    public static void ResetAll()
    {
        Overrides.Clear();
        SettingsService.Save();
        Changed?.Invoke();
    }

    /// <summary>The action using <paramref name="gesture"/>, or null.</summary>
    public static KeybindAction? Find(string gesture, string? except = null)
    {
        if (string.IsNullOrEmpty(gesture)) return null;
        return Actions.FirstOrDefault(a => a.Id != except && string.Equals(Get(a.Id), gesture, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Plain keys would fire while typing, so a shortcut needs Ctrl, Alt or Cmd, unless it is a function key.</summary>
    public static bool IsAllowed(string gesture)
    {
        var parts = gesture.Split('+');
        var key = parts[^1];
        if (parts.Length > 1 && parts[..^1].Any(m => m is "Ctrl" or "Alt" or "Meta")) return true;
        return key.Length >= 2 && key[0] == 'F' && int.TryParse(key[1..], out var n) && n is >= 1 and <= 24;
    }

    /// <summary>Puts the modifiers of a gesture in the canonical order.</summary>
    public static string Normalize(string gesture)
    {
        var parts = gesture.Split('+');
        var mods = parts[..^1];
        var ordered = new[] { "Ctrl", "Alt", "Shift", "Meta" }.Where(m => mods.Contains(m, StringComparer.OrdinalIgnoreCase));
        return string.Join('+', ordered.Append(parts[^1]));
    }

    /// <summary>Readable text for a gesture, e.g. "Ctrl + 1" or "Cmd + ,".</summary>
    public static string Display(string gesture)
    {
        if (string.IsNullOrEmpty(gesture)) return L.T("Not set");
        return string.Join(" + ", gesture.Split('+').Select(DisplayPart));
    }

    private static string DisplayPart(string p) => p switch
    {
        "Meta" => OperatingSystem.IsMacOS() ? "Cmd" : "Win",
        "Alt" => OperatingSystem.IsMacOS() ? "Option" : "Alt",
        "OemComma" => ",",
        "OemPeriod" => ".",
        "OemPlus" => "=",
        "OemMinus" => "-",
        "OemQuestion" => "/",
        "OemSemicolon" => ";",
        "OemQuotes" => "'",
        "OemOpenBrackets" => "[",
        "OemCloseBrackets" => "]",
        "OemPipe" or "OemBackslash" => "\\",
        "OemTilde" => "`",
        "Add" => "Num +",
        "Subtract" => "Num -",
        "Multiply" => "Num *",
        "Divide" => "Num /",
        "Decimal" => "Num .",
        "Back" => "Backspace",
        "Escape" => "Esc",
        "PageUp" => "Page Up",
        "PageDown" => "Page Down",
        "Left" => "←",
        "Right" => "→",
        "Up" => "↑",
        "Down" => "↓",
        _ when p.Length == 2 && p[0] == 'D' && char.IsDigit(p[1]) => p[1..],
        _ when p.StartsWith("NumPad") => "Num " + p[6..],
        _ => p,
    };

    /// <summary>Runs the action of a launcher-wide shortcut. False when nothing happened, so the key keeps its usual meaning.
    /// Fullscreen keys are handled by the window itself.</summary>
    public static bool Run(string id)
    {
        var main = MainViewModel.Instance;
        if (main == null || main.Onboarding != null || main.Dialog != null || !main.IsShellEnabled) return false;
        if (id != Search) main.Search.Close();
        switch (id)
        {
            case Search:
                main.Search.Toggle();
                return true;
            case Fullscreen when ToggleFullscreen != null:
                ToggleFullscreen();
                return true;
            case "home":
                main.GoHomeCommand.Execute(null);
                return true;
            case "serverpacks" or "discover" or "profile" or "presets" or "downloads" or "lan" or "settings":
                main.Nav = id;
                return true;
            case "newinstance":
                main.Home.NewInstanceCommand.Execute(null);
                return true;
            case "launch" when main.CurrentPage is InstanceViewModel inst:
                inst.LaunchCommand.Execute(null);
                return true;
            case "back":
                switch (main.CurrentPage)
                {
                    case InstanceViewModel inst:
                        inst.BackCommand.Execute(null);
                        return true;
                    case ModpackPageViewModel:
                        main.ShowDiscover();
                        return true;
                    case ServerPackViewModel:
                        main.CloseServerPack();
                        return true;
                }
                return false;
        }
        return false;
    }
}
