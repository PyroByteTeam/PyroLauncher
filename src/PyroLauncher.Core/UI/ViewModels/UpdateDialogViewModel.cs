using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PyroLauncher.Core;

namespace PyroLauncher.UI.ViewModels;

/// <summary>Launcher update prompt with the changes between the installed version and the new one.</summary>
public partial class UpdateDialogViewModel : ObservableObject
{
    public string Title { get; }
    public string Message { get; }
    public string PrimaryText { get; }
    public string? SecondaryText { get; }
    public bool HasSecondary => SecondaryText != null;
    public TaskCompletionSource<string?> Result { get; } = new();

    [ObservableProperty] private bool _isLoading = true;
    [ObservableProperty] private IReadOnlyList<ChangelogRelease> _changes = [];
    [ObservableProperty] private string? _notice;
    public bool HasChanges => Changes.Count > 0;
    public string ChangelogUrl => Core.Changelog.PageUrl(Loc.Instance.Language);

    private readonly Version _target;

    /// <param name="canBackup">The primary action updates the launcher in place, so a backup of the data can be offered for it.</param>
    public UpdateDialogViewModel(Version target, string title, string message, string primaryText, string? secondaryText, bool canBackup = false)
    {
        _target = target;
        Title = title;
        Message = message;
        PrimaryText = primaryText;
        SecondaryText = secondaryText;
        CanBackup = canBackup;
        _ = LoadChanges();
    }

    // ---- Optional backup before updating ----

    public bool CanBackup { get; }
    /// <summary>Off by default; the warning about its size only appears once it is turned on.</summary>
    [ObservableProperty] private bool _backup;
    [ObservableProperty] private string _backupFolder = "";
    [ObservableProperty] private string? _backupWarning;
    [ObservableProperty] private string? _backupError;
    private Task<long>? _measure;

    /// <summary>The folder the backup goes into when the update is chosen with the backup on.</summary>
    public string? BackupRoot => Backup ? DataBackup.FullPath(BackupFolder) : null;

    partial void OnBackupChanged(bool value)
    {
        BackupError = null;
        if (!value) return;
        if (BackupFolder.Trim().Length == 0) BackupFolder = DataBackup.DefaultRoot;
        _measure ??= Task.Run(() => DataBackup.Measure(DataBackup.Items()));
        _ = ShowBackupWarning();
    }

    partial void OnBackupFolderChanged(string value)
    {
        BackupError = null;
        if (Backup) _ = ShowBackupWarning();
    }

    private async Task ShowBackupWarning()
    {
        if (_measure is not { IsCompleted: true }) BackupWarning = L.T("Measuring your data…");
        var bytes = await _measure!;
        var root = DataBackup.FullPath(BackupFolder);
        var drive = root != null ? Path.GetPathRoot(root) is { Length: > 0 } r ? r : root : "?";
        BackupWarning = L.F("All of your settings, accounts, instances and server packs will be copied: this takes about {0} more on {1}. Downloaded game files, Java and caches are not copied, they are downloaded again when needed.\nThe backup is never deleted automatically. Delete it yourself once you no longer need it.",
            DownloadManager.FormatBytes(bytes), drive);
        BackupError = Backup ? DataBackup.Validate(root, DataBackup.Items(), bytes) : null;
    }

    [RelayCommand]
    private async Task BrowseBackup()
    {
        var initial = Directory.Exists(BackupFolder) ? BackupFolder : null;
        if (await Ui.Platform.PickFolderAsync(L.T("Choose where to keep the backup"), initial) is { } dir) BackupFolder = dir;
    }

    partial void OnChangesChanged(IReadOnlyList<ChangelogRelease> value) => OnPropertyChanged(nameof(HasChanges));

    private async Task LoadChanges()
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var releases = await Core.Changelog.FetchAsync(Loc.Instance.Language, cts.Token);
            Changes = Core.Changelog.Between(releases, Updater.Current, _target);
            if (Changes.Count == 0 || Changes[0].ParsedVersion != Core.Changelog.Normalize(_target))
                Notice = Changes.Count == 0
                    ? L.F("The list of changes for {0} isn't published yet.", _target.ToString(3))
                    : L.F("The list of changes for {0} isn't published yet. Changes from earlier versions are below.", _target.ToString(3));
        }
        catch (Exception ex)
        {
            Log.Info("Update changelog unavailable: " + ex.Message);
            Notice = L.T("Couldn't load the list of changes: the website is unavailable. You can still update.");
        }
        finally { IsLoading = false; }
    }

    [RelayCommand]
    private async Task Primary()
    {
        if (CanBackup && Backup)
        {
            var bytes = await (_measure ??= Task.Run(() => DataBackup.Measure(DataBackup.Items())));
            if (DataBackup.Validate(BackupRoot, DataBackup.Items(), bytes) is { } err) { BackupError = err; return; }
        }
        Dialogs.Close(this);
        Result.TrySetResult(PrimaryText);
    }
    [RelayCommand] private void Secondary() { Dialogs.Close(this); Result.TrySetResult(SecondaryText); }
    [RelayCommand] private void Cancel() { Dialogs.Close(this); Result.TrySetResult(null); }
    [RelayCommand] private void OpenChangelog() => Dialogs.OpenUrl(ChangelogUrl);
}
