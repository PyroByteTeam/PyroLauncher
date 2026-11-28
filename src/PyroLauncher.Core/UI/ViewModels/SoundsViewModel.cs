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
            _owner.Reload();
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
    public bool HasCustom => SoundService.CustomPath(Kind) != null;

    public void Rebuild()
    {
        _rebuilding = true;
        Options.Clear();
        foreach (var p in SoundService.Packs) Options.Add(new(p.Id, L.T(p.Name)));
        if (HasCustom) Options.Add(new(SoundService.CustomId, L.F("Custom: {0}", C.CustomName ?? C.CustomFile ?? "")));
        _rebuilding = false;
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(HasCustom));
    }

    [RelayCommand]
    private void Play() => SoundService.Preview(Kind);

    [RelayCommand]
    private async Task Upload()
    {
        var path = await Ui.Platform.PickFileAsync(L.T("Choose a sound"), [new FileFilter(L.T("Sounds"), "*.mp3", "*.ogg")]);
        if (path == null) return;
        try
        {
            SoundService.SetCustom(Kind, path);
            _owner.Save();
            Rebuild();
            _owner.Reload();
            SoundService.Preview(Kind);
        }
        catch (Exception ex) { Dialogs.Toast(ex.Message, true); }
    }

    [RelayCommand]
    private void RemoveCustom()
    {
        SoundService.RemoveCustom(Kind);
        _owner.Save();
        Rebuild();
        _owner.Reload();
    }
}

/// <summary>Settings → Sounds: the master switch and volume, and a section per kind of sound.</summary>
public partial class SoundsViewModel : ObservableObject
{
    private static SoundSettings S => SettingsService.Current.Sounds;
    private readonly DispatcherTimer _saveTimer;

    public List<SoundEventItem> Events { get; }
    public List<Choice<string>> PackOptions { get; } = SoundService.Packs.Select(p => new Choice<string>(p.Id, L.T(p.Name))).ToList();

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
    }

    internal void Save()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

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

    /// <summary>Shortcut: gives every event the sound of one pack. Shows a pack only while all events use it.</summary>
    public Choice<string>? PackForAll
    {
        get
        {
            var first = SoundService.Choice(SoundKind.Click).Pack;
            return Enum.GetValues<SoundKind>().All(k => SoundService.Choice(k).Pack == first)
                ? PackOptions.FirstOrDefault(o => o.Value == first) : null;
        }
        set
        {
            if (value == null) return;
            foreach (var kind in Enum.GetValues<SoundKind>()) SoundService.Choice(kind).Pack = value.Value;
            Save();
            foreach (var e in Events) e.Rebuild();
            SoundService.Preview(SoundKind.Success);
        }
    }

    /// <summary>Refreshes "use one pack" after a single event was changed.</summary>
    public void Reload() => OnPropertyChanged(nameof(PackForAll));
}
