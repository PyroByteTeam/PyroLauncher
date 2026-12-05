using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PyroLauncher.Content;
using PyroLauncher.Core;
using PyroLauncher.Instances;

namespace PyroLauncher.UI.ViewModels;

/// <summary>Decoded screenshot thumbnails: recent ones stay in memory so galleries reopen instantly.</summary>
public static class ThumbnailCache
{
    // ~360 KB per 400px thumbnail: about 30 MB held strongly at most.
    private static readonly ImageCache<object> Cache = new(80);

    public static Task<object?> GetAsync(string path, int width = 400)
    {
        DateTime mtime;
        try { mtime = File.GetLastWriteTimeUtc(path); } catch { return Task.FromResult<object?>(null); }
        var key = $"{path}|{mtime.Ticks}|{width}";
        if (Cache.TryGet(key, out var hit)) return Task.FromResult<object?>(hit);
        return Task.Run(() =>
        {
            object? img = null;
            try
            {
                img = Ui.LoadImageFile(path, width);
            }
            catch { }
            if (img != null) Cache.Set(key, img);
            return img;
        });
    }
}

public partial class InstanceViewModel : ObservableObject
{
    public Instance Instance { get; }
    private readonly Dictionary<string, object> _tabs = [];
    private readonly List<Action> _unsub = [];

    [ObservableProperty] private string _tab;
    [ObservableProperty] private object? _currentTab;

    public bool ConsoleEnabled => SettingsService.Current.OpenConsoleOnLaunch;

    public InstanceViewModel(Instance inst)
    {
        Instance = inst;
        LoadLinkedServers();
        Servers.ServerPackManager.Changed += LoadLinkedServers;
        _unsub.Add(() => Servers.ServerPackManager.Changed -= LoadLinkedServers);
        _tab = inst.IsModpack ? "modpack" : "mods";
        Instance.PropertyChanged += OnInstanceChanged;
        SettingsService.AppearanceChanged += OnAppearanceChanged;
        CurrentTab = GetTab(Tab);
    }

    /// <summary>Unsubscribe from long-lived events when the page is left.</summary>
    public void Detach()
    {
        Instance.PropertyChanged -= OnInstanceChanged;
        SettingsService.AppearanceChanged -= OnAppearanceChanged;
        foreach (var u in _unsub) u();
        _unsub.Clear();
        foreach (var t in _tabs.Values.OfType<ContentTabViewModel>()) t.Detach();
        foreach (var t in _tabs.Values.OfType<VersionsViewModel>()) t.Detach();
    }

    private void OnAppearanceChanged()
    {
        OnPropertyChanged(nameof(ConsoleEnabled));
        foreach (var t in _tabs.Values.OfType<ContentTabViewModel>()) t.OnAppearanceChanged();
    }

    private void OnInstanceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Instance.IsRunning) or nameof(Instance.IsBusy) or nameof(Instance.IsInstalled))
        {
            OnPropertyChanged(nameof(LaunchText));
            OnPropertyChanged(nameof(LaunchGlyph));
            OnPropertyChanged(nameof(LaunchTip));
        }
        if (e.PropertyName == nameof(Instance.IsVersionControlled) && !Instance.IsVersionControlled && Tab == "versions")
            Tab = "settings";
    }

    public string LaunchText => Instance.IsBusy ? L.T("Cancel") : Instance.IsRunning ? L.T("Stop") : Instance.IsInstalled ? L.T("Play") : L.T("Install");
    public string LaunchGlyph => Instance.IsBusy || Instance.IsRunning ? "" : Instance.IsInstalled ? "" : "";
    public string? LaunchTip => Instance.IsInstalled || Instance.IsBusy || Instance.IsRunning ? null : L.T("Downloads the game, mod loader and Java so the instance is ready to play");

    partial void OnTabChanged(string value) => CurrentTab = GetTab(value);

    private object GetTab(string key)
    {
        if (_tabs.TryGetValue(key, out var vm))
        {
            if (vm is ContentTabViewModel c) c.RefreshIfStale();
            if (vm is ScreenshotsViewModel s) s.Load();
            if (vm is VersionsViewModel v) v.Load();
            if (vm is InstanceSettingsViewModel st) st.SyncVersionControl();
            return vm;
        }
        vm = key switch
        {
            "modpack" => new ModpackPageViewModel(Instance),
            "mods" => new ContentTabViewModel(Instance, ContentType.Mod),
            "resourcepacks" => new ContentTabViewModel(Instance, ContentType.ResourcePack),
            "shaders" => new ContentTabViewModel(Instance, ContentType.ShaderPack),
            "versions" => new VersionsViewModel(Instance),
            "screenshots" => new ScreenshotsViewModel(Instance),
            "servers" => new ServersViewModel(Instance),
            "logs" => new LogsViewModel(Instance),
            "settings" => new InstanceSettingsViewModel(Instance),
            _ => new LogsViewModel(Instance),
        };
        _tabs[key] = vm;
        return vm;
    }

    [RelayCommand]
    private void Back()
    {
        Detach();
        MainViewModel.Instance.GoHomeCommand.Execute(null);
    }

    [RelayCommand]
    private async Task Launch()
    {
        await LaunchService.PrimaryActionAsync(Instance);
    }

    /// <summary>Server packs linked to this instance; each gets a start/stop button next to Play.</summary>
    public ObservableCollection<Servers.ServerPack> LinkedServers { get; } = [];
    public bool HasLinkedServers => LinkedServers.Count > 0;

    private void LoadLinkedServers()
    {
        LinkedServers.Clear();
        foreach (var p in Servers.ServerPackManager.LinkedTo(Instance)) LinkedServers.Add(p);
        OnPropertyChanged(nameof(HasLinkedServers));
    }

    [RelayCommand] private async Task ToggleServer(Servers.ServerPack pack) => await ServerService.ToggleAsync(pack);
    [RelayCommand] private void OpenServer(Servers.ServerPack pack) => ServerService.Open(pack);

    [RelayCommand]
    private void OpenFolder() => Dialogs.OpenPath(Instance.GameDir);

    [RelayCommand]
    private void OpenConsole() => Ui.Platform.ShowConsole(Instance, true);
}

public partial class LogsViewModel(Instance inst) : ObservableObject
{
    public Instance Instance { get; } = inst;
    public bool ConsoleEnabled => SettingsService.Current.OpenConsoleOnLaunch;

    [RelayCommand]
    private void OpenConsole() => Ui.Platform.ShowConsole(Instance, true);

    [RelayCommand]
    private void Clear() => Instance.ClearLog();

    [RelayCommand]
    private void OpenLogsFolder()
    {
        var dir = Path.Combine(Instance.GameDir, "logs");
        Dialogs.OpenPath(Directory.Exists(dir) ? dir : Instance.GameDir);
    }

    [RelayCommand]
    private void OpenCrashReports()
    {
        var dir = Path.Combine(Instance.GameDir, "crash-reports");
        if (Directory.Exists(dir)) Dialogs.OpenPath(dir);
        else Dialogs.Toast(L.T("No crash reports yet."));
    }
}
