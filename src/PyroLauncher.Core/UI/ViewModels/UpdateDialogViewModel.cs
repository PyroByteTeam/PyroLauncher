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

    public UpdateDialogViewModel(Version target, string title, string message, string primaryText, string? secondaryText)
    {
        _target = target;
        Title = title;
        Message = message;
        PrimaryText = primaryText;
        SecondaryText = secondaryText;
        _ = LoadChanges();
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

    [RelayCommand] private void Primary() { Dialogs.Close(this); Result.TrySetResult(PrimaryText); }
    [RelayCommand] private void Secondary() { Dialogs.Close(this); Result.TrySetResult(SecondaryText); }
    [RelayCommand] private void Cancel() { Dialogs.Close(this); Result.TrySetResult(null); }
    [RelayCommand] private void OpenChangelog() => Dialogs.OpenUrl(ChangelogUrl);
}
