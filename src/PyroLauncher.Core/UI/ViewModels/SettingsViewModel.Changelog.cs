using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PyroLauncher.Core;

namespace PyroLauncher.UI.ViewModels;

public partial class ChangelogReleaseViewModel(ChangelogRelease release, bool expanded) : ObservableObject
{
    public ChangelogRelease Release { get; } = release;
    [ObservableProperty] private bool _isExpanded = expanded;
}

public partial class SettingsViewModel
{
    public ObservableCollection<ChangelogReleaseViewModel> Changelog { get; } = [];
    [ObservableProperty] private bool _isChangelogExpanded;
    [ObservableProperty] private bool _isChangelogLoading;
    [ObservableProperty] private string? _changelogStatus;
    private string? _changelogLanguage;
    public string ChangelogUrl => Core.Changelog.PageUrl(Loc.Instance.Language);

    partial void OnIsChangelogExpandedChanged(bool value)
    {
        if (value && _changelogLanguage != Loc.Instance.Language) _ = LoadChangelog();
    }

    [RelayCommand]
    private async Task LoadChangelog()
    {
        if (IsChangelogLoading) return;
        IsChangelogLoading = true;
        ChangelogStatus = null;
        var lang = Loc.Instance.Language;
        try
        {
            var releases = await Core.Changelog.FetchAsync(lang);
            Changelog.Clear();
            for (var i = 0; i < releases.Count; i++) Changelog.Add(new(releases[i], i == 0));
            _changelogLanguage = lang;
            if (releases.Count == 0) ChangelogStatus = L.T("No changelog entries found.");
        }
        catch (Exception ex)
        {
            Log.Warn($"Loading changelog failed: {ex.Message}");
            ChangelogStatus = L.F("Couldn't load the changelog: {0}", ex.Message);
        }
        finally { IsChangelogLoading = false; }
    }
}
