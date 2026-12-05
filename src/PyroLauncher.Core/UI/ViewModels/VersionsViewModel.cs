using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PyroLauncher.Core;
using PyroLauncher.Instances;

namespace PyroLauncher.UI.ViewModels;

/// <summary>Changes of one area (mods, configs…) as display lines.</summary>
public record ChangeGroup(string Title, List<string> Lines)
{
    public static List<ChangeGroup> From(IEnumerable<VersionChange> changes) =>
        changes.GroupBy(c => c.Area).OrderBy(g => g.Key)
            .Select(g => new ChangeGroup($"{ModpackVersions.AreaTitle(g.Key)} ({g.Count()})", g.Select(ModpackVersions.Describe).ToList()))
            .ToList();
}

public partial class VersionRow : ObservableObject
{
    public ModpackVersion Version { get; }
    public string Name => Version.Name;
    public bool IsTemp => Version.IsTemp;
    [ObservableProperty] private bool _isHead;
    [ObservableProperty] private bool _isExpanded;

    public VersionRow(ModpackVersion version, bool head)
    {
        Version = version;
        _isHead = head;
    }

    public string DateText => Version.Created.ToString("d MMM yyyy, HH:mm", L.Culture);
    public string StoredText => Version.StoredBytes > 0
        ? L.F("{0} files · {1} stored", Version.FileCount, DownloadManager.FormatBytes(Version.StoredBytes))
        : L.F("{0} files · nothing new stored", Version.FileCount);
    public string ComparedWith => Version.ParentName == null ? L.T("Compared with an empty instance") : L.F("Compared with \"{0}\"", Version.ParentName);
    public string Summary => ModpackVersions.Summary(Version.Changes);
    public bool HasChanges => Version.Changes.Count > 0;
    public List<ChangeGroup> Groups => ChangeGroup.From(Version.Changes);
    public string ChangesTitle => Version.ParentName == null
        ? L.F("Changes in \"{0}\"", Version.Name)
        : L.F("Changes from \"{0}\" to \"{1}\"", Version.ParentName, Version.Name);
    public string ChangesText => ModpackVersions.FormatText(ChangesTitle, Version.Changes);
}

/// <summary>A side of a comparison: a saved version, or the files in the instance right now (null id).</summary>
public record CompareOption(string? Id, string Name)
{
    public override string ToString() => Name;
}

/// <summary>The Version control tab of an instance: save, restore, delete and compare versions of its mods, packs and configs.</summary>
public partial class VersionsViewModel : ObservableObject
{
    public Instance Instance { get; }
    public ObservableCollection<VersionRow> Versions { get; } = [];
    public bool HasVersions => Versions.Count > 0;

    [ObservableProperty] private string _storageText = "";
    [ObservableProperty] private bool _showHint = SettingsService.Current.ShowVersionStorageHint;

    [ObservableProperty] private string _newName = "";
    [ObservableProperty] private bool _isWorking;
    [ObservableProperty] private string _workText = "";
    [ObservableProperty] private double _workProgress = -1;

    [ObservableProperty] private bool _isCheckingPending;
    [ObservableProperty] private List<ChangeGroup> _pendingGroups = [];
    [ObservableProperty] private string _pendingSummary = "";
    private List<VersionChange> _pending = [];
    public bool HasPending => _pending.Count > 0;

    public ObservableCollection<CompareOption> CompareOptions { get; } = [];
    [ObservableProperty] private CompareOption? _compareFrom;
    [ObservableProperty] private CompareOption? _compareTo;
    [ObservableProperty] private bool _isComparing;
    [ObservableProperty] private string? _compareText;
    public bool HasCompareText => CompareText != null;
    partial void OnCompareTextChanged(string? value) => OnPropertyChanged(nameof(HasCompareText));

    private int _pendingRun;

    public VersionsViewModel(Instance inst)
    {
        Instance = inst;
        ModpackVersions.Changed += OnHistoryChanged;
        Load();
    }

    public void Detach() => ModpackVersions.Changed -= OnHistoryChanged;

    private void OnHistoryChanged(Instance inst)
    {
        if (inst == Instance) Ui.Run(Reload);
    }

    /// <summary>Reloads the list and checks for unsaved changes (when the tab is opened again).</summary>
    public void Load()
    {
        Reload();
        _ = CheckPendingAsync();
    }

    private void Reload()
    {
        var h = ModpackVersions.Load(Instance);
        var expanded = Versions.Where(v => v.IsExpanded).Select(v => v.Version.Id).ToHashSet();
        Versions.Clear();
        foreach (var v in h.Versions.OrderByDescending(v => v.Created))
            Versions.Add(new VersionRow(v, v.Id == h.Head) { IsExpanded = expanded.Contains(v.Id) });
        OnPropertyChanged(nameof(HasVersions));

        var from = CompareFrom?.Id;
        var to = CompareTo?.Id;
        CompareOptions.Clear();
        CompareOptions.Add(new CompareOption(null, L.T("Current files")));
        foreach (var v in Versions) CompareOptions.Add(new CompareOption(v.Version.Id, $"{v.Name}  ({v.DateText})"));
        CompareFrom = CompareOptions.FirstOrDefault(o => o.Id == from && from != null) ?? CompareOptions.ElementAtOrDefault(Math.Min(1, CompareOptions.Count - 1));
        CompareTo = CompareOptions.FirstOrDefault(o => o.Id == to) ?? CompareOptions[0];

        _ = UpdateStorageAsync(h.Versions.Count);
    }

    private async Task UpdateStorageAsync(int count)
    {
        var size = await Task.Run(() => ModpackVersions.StorageSize(Instance));
        StorageText = L.IsRu
            ? $"{count} {L.Plural(count, "версия", "версии", "версий")} · {DownloadManager.FormatBytes(size)} на диске"
            : $"{count} {(count == 1 ? "version" : "versions")} · {DownloadManager.FormatBytes(size)} on disk";
    }

    private async Task CheckPendingAsync()
    {
        var run = ++_pendingRun;
        IsCheckingPending = true;
        try
        {
            var names = ModpackVersions.CollectNames(Instance);
            var changes = await ModpackVersions.PendingChangesAsync(Instance, names, CancellationToken.None);
            if (run != _pendingRun) return;
            _pending = changes;
            PendingGroups = ChangeGroup.From(changes);
            PendingSummary = changes.Count == 0
                ? (HasVersions ? L.T("The files match the current version.") : L.T("Nothing saved yet."))
                : ModpackVersions.Summary(changes);
            OnPropertyChanged(nameof(HasPending));
        }
        catch (Exception ex)
        {
            Log.Warn($"Checking unsaved changes failed: {ex.Message}");
            if (run == _pendingRun) PendingSummary = L.F("Could not check the files: {0}", ex.Message);
        }
        finally
        {
            if (run == _pendingRun) IsCheckingPending = false;
        }
    }

    [RelayCommand] private Task RefreshPending() => CheckPendingAsync();

    [RelayCommand]
    private void DismissHint()
    {
        ShowHint = false;
        SettingsService.Current.ShowVersionStorageHint = false;
        SettingsService.Save();
    }

    private bool CanChangeFiles()
    {
        if (Instance.IsRunning) { Dialogs.Toast(L.T("Close the game first: its files are in use while it runs."), true); return false; }
        if (Instance.IsBusy) { Dialogs.Toast(L.T("Wait until the instance finishes its current task."), true); return false; }
        return true;
    }

    [RelayCommand]
    private async Task Create()
    {
        if (IsWorking || !CanChangeFiles()) return;
        var name = string.IsNullOrWhiteSpace(NewName) ? L.F("Version {0}", Versions.Count + 1) : NewName.Trim();
        IsWorking = true;
        WorkProgress = -1;
        WorkText = L.T("Reading files…");
        var progress = new Progress<TaskProgress>(p => { WorkText = p.Message; WorkProgress = p.Fraction; });
        try
        {
            var names = ModpackVersions.CollectNames(Instance);
            var v = await ModpackVersions.CreateAsync(Instance, name, names, progress, CancellationToken.None);
            NewName = "";
            Dialogs.Toast(L.F("Saved version \"{0}\"", v.Name), sound: SoundKind.Success);
        }
        catch (Exception ex)
        {
            Log.Error("Saving a version failed", ex);
            Dialogs.Toast(L.F("Could not save the version: {0}", ex.Message), true);
        }
        finally { IsWorking = false; }
        await CheckPendingAsync();
    }

    [RelayCommand]
    private async Task Restore(VersionRow row)
    {
        if (IsWorking || !CanChangeFiles()) return;
        var message = HasPending
            ? L.F("Make this instance's mods, resource packs, shaders and configs match \"{0}\"? Your unsaved changes are saved first as a temporary version.", row.Name)
            : L.F("Make this instance's mods, resource packs, shaders and configs match \"{0}\"?", row.Name);
        if (!await Dialogs.ConfirmAsync(L.T("Restore version"), message, L.T("Restore"))) return;
        if (!CanChangeFiles()) return;

        var dialog = new VersionRestoreViewModel(Instance, row.Version);
        Dialogs.Show(dialog);
        await dialog.RunAsync(ModpackVersions.CollectNames(Instance));
        await CheckPendingAsync();
    }

    [RelayCommand]
    private async Task Delete(VersionRow row)
    {
        if (IsWorking) return;
        var message = row.IsHead
            ? L.F("Delete \"{0}\"? The instance's files stay as they are; files only this version kept are removed from the history.", row.Name)
            : L.F("Delete \"{0}\"? Files only this version kept are removed from the history. This cannot be undone.", row.Name);
        if (!await Dialogs.ConfirmAsync(L.T("Delete version"), message, L.T("Delete"), true)) return;
        try
        {
            await ModpackVersions.DeleteAsync(Instance, row.Version.Id);
            Dialogs.Toast(L.F("Deleted version \"{0}\"", row.Name));
        }
        catch (Exception ex) { Dialogs.Toast(L.F("Delete failed: {0}", ex.Message), true); }
        await CheckPendingAsync();
    }

    [RelayCommand]
    private async Task Rename(VersionRow row)
    {
        var name = await Dialogs.PromptAsync(L.T("Rename version"), L.T("Name"), row.Name, L.T("Save"));
        if (string.IsNullOrWhiteSpace(name) || name == row.Name) return;
        await ModpackVersions.RenameAsync(Instance, row.Version.Id, name);
    }

    [RelayCommand]
    private async Task CopyChanges(VersionRow row)
    {
        await Ui.Platform.SetClipboardTextAsync(row.ChangesText);
        Dialogs.Toast(L.T("Changes copied"));
    }

    [RelayCommand] private void PopOutChanges(VersionRow row) => Ui.Platform.ShowTextWindow(row.ChangesTitle, row.ChangesText);

    private string PendingTitle => Versions.FirstOrDefault(v => v.IsHead) is { } head
        ? L.F("Unsaved changes since \"{0}\"", head.Name)
        : L.T("Unsaved changes");

    [RelayCommand]
    private async Task CopyPending()
    {
        await Ui.Platform.SetClipboardTextAsync(ModpackVersions.FormatText(PendingTitle, _pending));
        Dialogs.Toast(L.T("Changes copied"));
    }

    [RelayCommand] private void PopOutPending() => Ui.Platform.ShowTextWindow(PendingTitle, ModpackVersions.FormatText(PendingTitle, _pending));

    private string CompareTitle => L.F("Changes from \"{0}\" to \"{1}\"", CompareFrom?.Name.Split("  (")[0], CompareTo?.Name.Split("  (")[0]);

    [RelayCommand]
    private async Task Compare()
    {
        if (CompareFrom == null || CompareTo == null) return;
        IsComparing = true;
        try
        {
            var names = ModpackVersions.CollectNames(Instance);
            var changes = await ModpackVersions.CompareAsync(Instance, CompareFrom.Id, CompareTo.Id, names, CancellationToken.None);
            CompareText = ModpackVersions.FormatText(CompareTitle, changes);
        }
        catch (Exception ex) { Dialogs.Toast(L.F("Could not compare: {0}", ex.Message), true); }
        finally { IsComparing = false; }
    }

    [RelayCommand]
    private async Task CopyCompare()
    {
        if (CompareText == null) return;
        await Ui.Platform.SetClipboardTextAsync(CompareText);
        Dialogs.Toast(L.T("Changes copied"));
    }

    [RelayCommand]
    private void PopOutCompare()
    {
        if (CompareText != null) Ui.Platform.ShowTextWindow(CompareTitle, CompareText);
    }

    [RelayCommand] private void OpenFolder() => Dialogs.OpenPath(System.IO.Directory.Exists(ModpackVersions.Root(Instance)) ? ModpackVersions.Root(Instance) : Instance.Dir);

    /// <summary>Deletes every version and change list and turns version control off. The instance's files are left as they are.</summary>
    [RelayCommand]
    private async Task RemoveVersionControl()
    {
        if (IsWorking) return;
        var count = Versions.Count;
        var size = DownloadManager.FormatBytes(await Task.Run(() => ModpackVersions.StorageSize(Instance)));
        var message = L.F("Remove version control from \"{0}\"?\n\nAll {1} saved version(s) and their change lists ({2}) are deleted permanently. The mods, resource packs, shaders and configs the instance has right now stay as they are.\n\nThis cannot be undone: you will not be able to restore any earlier version.",
            Instance.Name, count, size);
        if (!await Dialogs.ConfirmAsync(L.T("Remove version control"), message, L.T("Remove permanently"), true)) return;

        IsWorking = true;
        WorkText = L.T("Removing version control…");
        WorkProgress = -1;
        try
        {
            await ModpackVersions.DeleteAllAsync(Instance);
            Instance.Config.VersionControl = false;
            Instance.Save();
            Instance.Refresh();
            Dialogs.Toast(L.F("Version control removed from \"{0}\". The current files were kept.", Instance.Name));
        }
        catch (Exception ex)
        {
            Log.Error("Removing version control failed", ex);
            Dialogs.Toast(L.F("Could not remove version control: {0}", ex.Message), true);
        }
        finally { IsWorking = false; }
    }
}

/// <summary>Shown while a version is restored. It locks the launcher until the files match the version; it can only be
/// closed when the restore failed.</summary>
public partial class VersionRestoreViewModel : ObservableObject, ILockingDialog
{
    private readonly Instance _inst;
    private readonly ModpackVersion _version;

    public string Heading { get; }
    [ObservableProperty] private string _progressText = L.T("Reading files…");
    [ObservableProperty] private double _progress = -1;
    [ObservableProperty] private bool _isFailed;
    [ObservableProperty] private string _error = "";
    public bool IsWorking => !IsFailed;
    partial void OnIsFailedChanged(bool value) => OnPropertyChanged(nameof(IsWorking));

    public VersionRestoreViewModel(Instance inst, ModpackVersion version)
    {
        _inst = inst;
        _version = version;
        Heading = L.F("Restoring \"{0}\"", version.Name);
    }

    public async Task RunAsync(IReadOnlyDictionary<string, (string Name, string Version)> names)
    {
        _inst.IsBusy = true;
        _inst.Status = Heading;
        _inst.Progress = -1;
        var progress = new Progress<TaskProgress>(p =>
        {
            ProgressText = p.Message;
            Progress = p.Fraction;
            _inst.Status = p.Message;
            _inst.Progress = p.Fraction;
        });
        try
        {
            var result = await ModpackVersions.RestoreAsync(_inst, _version.Id, names, progress, CancellationToken.None);
            Dialogs.Close(this);
            Dialogs.Toast(result.Temp != null
                ? L.F("Restored \"{0}\". Your previous files were saved as \"{1}\".", _version.Name, result.Temp.Name)
                : L.F("Restored \"{0}\".", _version.Name), sound: SoundKind.Success);
        }
        catch (Exception ex)
        {
            Log.Error($"Restoring version {_version.Id} failed", ex);
            Error = ex is RestoreIncompleteException ? ex.Message : L.F("The instance's files were not changed. {0}", ex.Message);
            IsFailed = true;
        }
        finally
        {
            _inst.IsBusy = false;
            _inst.Status = null;
            _inst.Progress = -1;
        }
    }

    [RelayCommand]
    private void Close()
    {
        if (IsFailed) Dialogs.Close(this);
    }
}
