using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace PyroLauncher.UI.ViewModels;

/// <summary>Settings → Keybinds: one row per launcher shortcut, recorded by pressing the new keys.</summary>
public partial class KeybindsViewModel : ObservableObject
{
    public ObservableCollection<KeybindItem> General { get; } = [];
    public ObservableCollection<KeybindItem> Pages { get; } = [];

    /// <summary>The row waiting for keys, or null.</summary>
    [ObservableProperty] private KeybindItem? _recording;
    /// <summary>Why the last pressed keys were not accepted.</summary>
    [ObservableProperty] private string? _hint;

    public bool AnyChanged => All.Any(i => !i.IsDefault);

    private IEnumerable<KeybindItem> All => General.Concat(Pages);

    public KeybindsViewModel()
    {
        foreach (var a in Keybinds.Actions)
            (a.Group == "pages" ? Pages : General).Add(new KeybindItem(this, a));
    }

    partial void OnRecordingChanged(KeybindItem? oldValue, KeybindItem? newValue)
    {
        if (oldValue != null) oldValue.IsRecording = false;
        if (newValue != null) newValue.IsRecording = true;
        Hint = null;
    }

    internal void StartRecording(KeybindItem item) => Recording = Recording == item ? null : item;

    public void CancelRecording() => Recording = null;

    /// <summary>Keys pressed while a row is recording. Esc alone cancels.</summary>
    public void Record(string gesture)
    {
        if (Recording is not { } item) return;
        gesture = Keybinds.Normalize(gesture);
        if (gesture == "Escape")
        {
            CancelRecording();
            return;
        }
        if (!Keybinds.IsAllowed(gesture))
        {
            Hint = L.T("Use Ctrl, Alt or Cmd together with a key, or a function key (F1-F24).");
            return;
        }
        if (Keybinds.Find(gesture, item.Id) is { } other)
        {
            Keybinds.Set(other.Id, "");
            Dialogs.Toast(L.F("{0} was removed from “{1}”.", Keybinds.Display(gesture), other.Title));
        }
        Keybinds.Set(item.Id, gesture);
        Recording = null;
        Refresh();
    }

    internal void Refresh()
    {
        foreach (var i in All) i.Refresh();
        OnPropertyChanged(nameof(AnyChanged));
    }

    [RelayCommand]
    private void ResetAll()
    {
        Recording = null;
        Keybinds.ResetAll();
        Refresh();
    }
}

public partial class KeybindItem : ObservableObject
{
    private readonly KeybindsViewModel _owner;
    private readonly KeybindAction _action;

    public KeybindItem(KeybindsViewModel owner, KeybindAction action)
    {
        _owner = owner;
        _action = action;
    }

    public string Id => _action.Id;
    public string Title => _action.Title;
    public string Description => _action.Description;
    public string Gesture => Keybinds.Get(Id);
    public bool IsSet => Gesture.Length > 0;
    public bool IsDefault => Keybinds.IsDefault(Id);
    public string GestureText => IsRecording ? L.T("Press keys…") : Keybinds.Display(Gesture);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GestureText))]
    private bool _isRecording;

    internal void Refresh()
    {
        OnPropertyChanged(nameof(Gesture));
        OnPropertyChanged(nameof(IsSet));
        OnPropertyChanged(nameof(IsDefault));
        OnPropertyChanged(nameof(GestureText));
    }

    [RelayCommand]
    private void Record() => _owner.StartRecording(this);

    [RelayCommand]
    private void Clear()
    {
        _owner.CancelRecording();
        Keybinds.Set(Id, "");
        _owner.Refresh();
    }

    [RelayCommand]
    private void Reset()
    {
        _owner.CancelRecording();
        var gesture = Keybinds.DefaultOf(_action);
        if (Keybinds.Find(gesture, Id) is { } other)
        {
            Keybinds.Set(other.Id, "");
            Dialogs.Toast(L.F("{0} was removed from “{1}”.", Keybinds.Display(gesture), other.Title));
        }
        Keybinds.Reset(Id);
        _owner.Refresh();
    }
}
