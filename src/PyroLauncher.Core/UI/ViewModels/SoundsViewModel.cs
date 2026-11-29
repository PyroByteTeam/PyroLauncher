using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PyroLauncher.Core;

namespace PyroLauncher.UI.ViewModels;

/// <summary>One event on Settings → Sounds: whether it plays, its sound and its volume.</summary>
public partial class SoundEventItem : ObservableObject
{
    private readonly SoundsViewModel _owner;
    private bool _rebuilding;

    public SoundKind Kind { get; }
    public string Title { get; }
    public string Description { get; }
    public ObservableCollection<Choice<string>> Options { get; } = [];

    public SoundEventItem(SoundsViewModel owner, SoundKind kind, string title, string description)
    {
        _owner = owner;
        Kind = kind;
        Title = title;
        Description = description;
        Rebuild();
    }

    private SoundChoice C => SoundService.Choice(Kind);

    public bool Enabled
    {
        get => C.Enabled;
        set
        {
            if (value == C.Enabled) return;
            C.Enabled = value;
            _owner.Save();
            OnPropertyChanged();
        }
    }

    public Choice<string>? Selected
    {
        get => Options.FirstOrDefault(o => o.Value == C.Pack) ?? Options.FirstOrDefault();
        set
        {
            // Rebuilding the list clears the combo box for a moment; that isn't the user choosing anything.
            if (_rebuilding || value == null || value.Value == C.Pack) return;
            C.Pack = value.Value;
            _owner.Save();
            OnPropertyChanged();
            _owner.ReloadPack();
            SoundService.Preview(Kind);
        }
    }

    /// <summary>Volume of this event in percent, on top of the master volume.</summary>
    public double Volume
    {
        get => C.Volume;
        set
        {
            var v = (int)Math.Round(Math.Clamp(value, 0, 100));
            if (v == C.Volume) return;
            C.Volume = v;
            _owner.Save();
            OnPropertyChanged();
            OnPropertyChanged(nameof(VolumeText));
        }
    }

    public string VolumeText => $"{C.Volume}%";

    public void Rebuild()
    {
        _rebuilding = true;
        Options.Clear();
        foreach (var p in SoundService.Packs) Options.Add(new(p.Id, L.T(p.Name)));
        foreach (var s in SoundService.Library) Options.Add(new(SoundService.Ref(s), L.F("Custom: {0}", s.Name)));
        _rebuilding = false;
        // Everything may have changed (another pack, a deleted sound).
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand]
    private void Play() => SoundService.Preview(Kind);

    /// <summary>Adds a file to the library and gives it to this event in one go.</summary>
    [RelayCommand]
    private async Task Upload()
    {
        var path = await Ui.Platform.PickFileAsync(L.T("Choose a sound"), [new FileFilter(L.T("Sounds"), "*.mp3", "*.ogg")]);
        if (path == null) return;
        try
        {
            C.Pack = SoundService.Ref(SoundService.AddSound(path));
            _owner.Save();
            _owner.Rebuild();
            SoundService.Preview(Kind);
        }
        catch (Exception ex) { Dialogs.Toast(ex.Message, true); }
    }
}

/// <summary>One of the user's own sounds in the list on Settings → Sounds.</summary>
public partial class SoundLibraryItem(SoundsViewModel owner, CustomSound sound) : ObservableObject
{
    public string Name => sound.Name;

    [RelayCommand]
    private void Play() => SoundService.PreviewSound(sound);

    [RelayCommand]
    private Task Delete() => owner.DeleteSound(sound);
}

/// <summary>Settings → Sounds: the master switch and volume, packs, the user's sounds and a section per kind of sound.</summary>
public partial class SoundsViewModel : ObservableObject
{
    private const string UserPrefix = "pack:";
    private static SoundSettings S => SettingsService.Current.Sounds;
    private readonly DispatcherTimer _saveTimer;
    private bool _rebuilding;

    public List<SoundEventItem> Events { get; }
    /// <summary>Built-in packs, then the user's.</summary>
    public ObservableCollection<Choice<string>> PackOptions { get; } = [];
    public ObservableCollection<SoundLibraryItem> Library { get; } = [];

    public SoundsViewModel()
    {
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SettingsService.Save(); };
        Events =
        [
            new(this, SoundKind.Click, L.T("Click"), L.T("Buttons, menus and other things you press.")),
            new(this, SoundKind.Navigate, L.T("Page switch"), L.T("Moving between pages, tabs and sections.")),
            new(this, SoundKind.Toggle, L.T("Toggle"), L.T("Switches and checkboxes.")),
            new(this, SoundKind.Notification, L.T("Notification"), L.T("A message pops up in the corner.")),
            new(this, SoundKind.Success, L.T("Success"), L.T("An instance or modpack finished installing or importing.")),
            new(this, SoundKind.Error, L.T("Error"), L.T("Something failed or the game crashed.")),
            new(this, SoundKind.Launch, L.T("Game launch"), L.T("Minecraft is starting.")),
            new(this, SoundKind.Lobby, L.T("LAN lobby"), L.T("Players joining or leaving a lobby you host (needs player messages turned on on the LAN page).")),
        ];
        Rebuild();
    }

    /// <summary>Records a change in the active pack and writes the settings shortly after.</summary>
    internal void Save()
    {
        SoundService.SyncActivePack();
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    /// <summary>Refills every list after sounds or packs were added, removed or switched.</summary>
    internal void Rebuild()
    {
        _rebuilding = true;
        PackOptions.Clear();
        foreach (var p in SoundService.Packs) PackOptions.Add(new(p.Id, L.T(p.Name)));
        foreach (var p in SoundService.UserPacks) PackOptions.Add(new(UserPrefix + p.Id, p.Name));
        Library.Clear();
        foreach (var s in SoundService.Library) Library.Add(new(this, s));
        _rebuilding = false;
        foreach (var e in Events) e.Rebuild();
        OnPropertyChanged(nameof(HasSounds));
        ReloadPack();
    }

    public bool HasSounds => SoundService.Library.Count > 0;
    /// <summary>One of the user's own packs is selected, so it can be renamed or deleted.</summary>
    public bool HasUserPack => SoundService.ActivePack != null;

    public bool Enabled
    {
        get => S.Enabled;
        set { S.Enabled = value; Save(); OnPropertyChanged(); }
    }

    public double MasterVolume
    {
        get => S.MasterVolume;
        set
        {
            var v = (int)Math.Round(Math.Clamp(value, 0, 100));
            if (v == S.MasterVolume) return;
            S.MasterVolume = v;
            Save();
            OnPropertyChanged();
            OnPropertyChanged(nameof(MasterVolumeText));
        }
    }

    public string MasterVolumeText => $"{S.MasterVolume}%";

    /// <summary>The user pack in use, or the built-in one while all events have its sound; nothing when the choices are mixed.</summary>
    public Choice<string>? SelectedPack
    {
        get
        {
            if (SoundService.ActivePack is { } pack) return PackOptions.FirstOrDefault(o => o.Value == UserPrefix + pack.Id);
            var first = SoundService.BuiltInId;
            return Enum.GetValues<SoundKind>().All(k => SoundService.Choice(k).Pack == first)
                ? PackOptions.FirstOrDefault(o => o.Value == first) : null;
        }
        set
        {
            if (_rebuilding || value == null || value == SelectedPack) return;
            if (value.Value.StartsWith(UserPrefix, StringComparison.Ordinal))
            {
                if (SoundService.UserPacks.FirstOrDefault(p => UserPrefix + p.Id == value.Value) is not { } pack) return;
                SoundService.UsePack(pack);
            }
            else SoundService.UseBuiltIn(value.Value);
            Save();
            foreach (var e in Events) e.Rebuild();
            ReloadPack();
            SoundService.Preview(SoundKind.Success);
        }
    }

    internal void ReloadPack()
    {
        OnPropertyChanged(nameof(SelectedPack));
        OnPropertyChanged(nameof(HasUserPack));
    }

    // ---------- the user's sounds ----------

    [RelayCommand]
    private async Task AddSounds()
    {
        var paths = await Ui.Platform.PickFilesAsync(L.T("Add sounds"), [new FileFilter(L.T("Sounds"), "*.mp3", "*.ogg")]);
        if (paths.Count == 0) return;
        foreach (var path in paths)
        {
            try { SoundService.AddSound(path); }
            catch (Exception ex) { Dialogs.Toast($"{Path.GetFileName(path)}: {ex.Message}", true); }
        }
        Save();
        Rebuild();
    }

    internal async Task DeleteSound(CustomSound sound)
    {
        var (events, packs) = SoundService.Uses(sound);
        var message = events == 0 && packs == 0
            ? L.F("Delete the sound \"{0}\"?", sound.Name)
            : L.F("Delete the sound \"{0}\"? Events using it: {1}, packs using it: {2}. They go back to the default sound.", sound.Name, events, packs);
        if (!await Dialogs.ConfirmAsync(L.T("Delete sound"), message, L.T("Delete"), true)) return;
        SoundService.DeleteSound(sound);
        Save();
        Rebuild();
    }

    // ---------- packs ----------

    [RelayCommand]
    private async Task NewPack()
    {
        if (await Dialogs.PromptAsync(L.T("New sound pack"), L.T("Name"), SoundService.UniquePackName(L.T("My sounds")), L.T("Create")) is not { } name
            || string.IsNullOrWhiteSpace(name)) return;
        SoundService.CreatePack(name);
        Save();
        Rebuild();
    }

    [RelayCommand]
    private async Task RenamePack()
    {
        if (SoundService.ActivePack is not { } pack) return;
        if (await Dialogs.PromptAsync(L.T("Rename sound pack"), L.T("Name"), pack.Name, L.T("Save")) is not { } name
            || string.IsNullOrWhiteSpace(name)) return;
        SoundService.RenamePack(pack, name);
        Save();
        Rebuild();
    }

    [RelayCommand]
    private async Task DeletePack()
    {
        if (SoundService.ActivePack is not { } pack) return;
        if (!await Dialogs.ConfirmAsync(L.T("Delete sound pack"),
                L.F("Delete the pack \"{0}\"? Your sounds stay, and the events keep using them.", pack.Name), L.T("Delete"), true)) return;
        SoundService.DeletePack(pack);
        Save();
        Rebuild();
    }

    private static FileFilter PackFilter => new(L.T("PyroLauncher sound pack"), "*" + SoundService.PackExtension);

    /// <summary>Exports the selected user pack, or what the events use now.</summary>
    [RelayCommand]
    private async Task ExportPack()
    {
        var pack = SoundService.ActivePack;
        var name = pack?.Name ?? L.T("My sounds");
        var path = await Ui.Platform.SaveFileAsync(L.T("Export sound pack"), AppPaths.SanitizeFileName(name) + SoundService.PackExtension, [PackFilter]);
        if (path == null) return;
        try
        {
            SoundService.ExportPack(pack, name, path);
            Dialogs.Toast(L.F("Sound pack exported to {0}", Path.GetFileName(path)));
        }
        catch (Exception ex) { Dialogs.Toast(L.F("Couldn't export the sound pack: {0}", ex.Message), true); }
    }

    [RelayCommand]
    private async Task ImportPack()
    {
        var path = await Ui.Platform.PickFileAsync(L.T("Import sound pack"),
            [new FileFilter(L.T("Sound packs"), "*" + SoundService.PackExtension, "*.zip")]);
        if (path == null) return;
        try
        {
            using var sounds = await Task.Run(() => SoundService.ReadPack(path));
            var pack = SoundService.AddPack(sounds, Path.GetFileNameWithoutExtension(path));
            Dialogs.Toast(L.F("Sound pack \"{0}\" imported", pack.Name));
        }
        catch (Exception ex) { Dialogs.Toast(L.F("Couldn't import the sound pack: {0}", ex.Message), true); }
        finally
        {
            // Saved even after a failure: some sounds may be in the library already.
            _saveTimer.Stop();
            SettingsService.Save();
            Rebuild();
        }
    }
}
