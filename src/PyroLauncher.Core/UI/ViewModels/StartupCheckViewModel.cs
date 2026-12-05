using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PyroLauncher.Core;

namespace PyroLauncher.UI.ViewModels;

/// <summary>One row of the start-up check.</summary>
public partial class CheckItem(string title, Func<CheckResult> run) : ObservableObject
{
    public string Title { get; } = title;
    internal Func<CheckResult> Run { get; } = run;
    [ObservableProperty] private CheckState _state = CheckState.Pending;
    [ObservableProperty] private string _detail = "";
    [ObservableProperty] private IReadOnlyList<CheckProblem> _problems = [];
    public bool HasProblems => Problems.Count > 0;
    partial void OnProblemsChanged(IReadOnlyList<CheckProblem> value) => OnPropertyChanged(nameof(HasProblems));

    internal void Reset()
    {
        State = CheckState.Pending;
        Detail = "";
        Problems = [];
    }
}

/// <summary>
/// Shown over the whole window before the first launch, after an update (setup or in-app) and after a reinstall: checks the
/// program, data folders, settings, accounts, instances, server packs and downloads one by one, then continues on its own when
/// everything is in place, or waits so the user can read what isn't. Every problem has a help page: what it means and what to
/// try, then, only if that didn't help, a prompt for an AI assistant, and after that a prefilled GitHub bug report.
/// </summary>
public partial class StartupCheckViewModel : ObservableObject
{
    /// <summary>How long each row shows its spinner at least, so the steps can be followed.</summary>
    private static readonly TimeSpan MinStep = TimeSpan.FromMilliseconds(380);
    private static readonly TimeSpan Gap = TimeSpan.FromMilliseconds(90);
    private static readonly TimeSpan AutoContinue = TimeSpan.FromMilliseconds(1600);

    private readonly CheckReason _reason;
    private bool _started, _running, _closed;

    public ObservableCollection<CheckItem> Items { get; }
    [ObservableProperty] private double _progress;
    [ObservableProperty] private bool _isDone;
    [ObservableProperty] private CheckState _overall = CheckState.Running;

    /// <summary>Raised once the user continues (or it continues on its own).</summary>
    public event Action? Finished;

    public StartupCheckViewModel(CheckReason reason)
    {
        _reason = reason;
        Items =
        [
            new(L.T("Launcher program"), DataIntegrity.CheckProgram),
            new(L.T("Data folders"), DataIntegrity.CheckFolders),
            new(L.T("Settings and accounts"), DataIntegrity.CheckSettings),
            new(L.T("Instances"), DataIntegrity.CheckInstances),
            new(L.T("Server packs"), DataIntegrity.CheckServerPacks),
            new(L.T("Skins, themes and sounds"), DataIntegrity.CheckPersonal),
            new(L.T("Game files and Java"), DataIntegrity.CheckGameFiles),
        ];
    }

    public string Title => IsDone
        ? Overall switch
        {
            CheckState.Ok => L.T("Everything is in place"),
            CheckState.Warning => L.T("Ready, with a few notes"),
            _ => L.T("Some data needs your attention"),
        }
        : L.T("Checking your launcher");

    public string Subtitle => IsDone
        ? Overall switch
        {
            CheckState.Ok => _reason == CheckReason.FirstRun ? L.T("Ready for the first launch.") : L.T("Nothing was lost. Starting the launcher…"),
            CheckState.Warning => L.T("Nothing is missing, but have a look at the notes below."),
            _ => L.T("Something from your last session wasn't found. Nothing has been deleted; check the details below."),
        }
        : _reason switch
        {
            CheckReason.FirstRun => L.T("Making sure everything is ready for the first launch"),
            CheckReason.Updated when DataIntegrity.PreviousVersion is { } v =>
                L.F("Updated from {0} to {1}. Making sure nothing was lost.", v.ToString(3), DataIntegrity.Current.ToString(3)),
            CheckReason.Updated => L.F("Updated to {0}. Making sure nothing was lost.", DataIntegrity.Current.ToString(3)),
            CheckReason.Downgraded when DataIntegrity.PreviousVersion is { } v =>
                L.F("Switched from {0} to {1}. Making sure nothing was lost.", v.ToString(3), DataIntegrity.Current.ToString(3)),
            CheckReason.Reinstalled => L.T("The launcher was installed again. Making sure nothing was lost."),
            _ => L.T("Some files had to be repaired. Making sure nothing was lost."),
        };

    public bool ShowContinue => IsDone && Overall != CheckState.Ok;

    partial void OnIsDoneChanged(bool value) => Refresh();
    partial void OnOverallChanged(CheckState value) => Refresh();

    private void Refresh()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Subtitle));
        OnPropertyChanged(nameof(ShowContinue));
    }

    /// <summary>Runs the checks once, when the window is shown.</summary>
    public void Start()
    {
        if (_started) return;
        _started = true;
        Log.Info($"Start-up data check ({_reason})");
        _ = RunAsync();
    }

    private async Task RunAsync()
    {
        _running = true;
        try
        {
            for (var i = 0; i < Items.Count; i++)
            {
                var item = Items[i];
                item.State = CheckState.Running;
                var started = DateTime.UtcNow;
                CheckResult result;
                try { result = await Task.Run(item.Run); }
                catch (Exception ex)
                {
                    Log.Error($"Start-up check \"{item.Title}\" failed", ex);
                    result = new CheckResult(CheckState.Warning, L.T("Couldn't be checked"), [CheckProblem.Warning(ProblemKind.CheckFailed, ex.Message)]);
                }
                var left = MinStep - (DateTime.UtcNow - started);
                if (left > TimeSpan.Zero) await Task.Delay(left);

                item.Detail = result.Detail;
                item.Problems = result.Problems;
                item.State = result.State;
                if (result.State != CheckState.Ok)
                    Log.Warn($"Start-up check \"{item.Title}\": {result.State}: {string.Join(" | ", result.Problems.Select(p => p.Text))}");
                Progress = (i + 1.0) / Items.Count;
                await Task.Delay(Gap);
            }
        }
        finally { _running = false; }

        Overall = Items.Any(i => i.State == CheckState.Error) ? CheckState.Error
            : Items.Any(i => i.State == CheckState.Warning) ? CheckState.Warning
            : CheckState.Ok;
        IsDone = true;

        if (Overall == CheckState.Ok)
        {
            await Task.Delay(AutoContinue);
            if (Overall == CheckState.Ok && Help == null) Continue();
        }
    }

    /// <summary>Reads the data again (a drive plugged back in, a folder restored) and runs every check against the same baseline.</summary>
    [RelayCommand]
    private async Task CheckAgain()
    {
        if (_running || _closed) return;
        CloseHelp();
        try { DataIntegrity.Recheck(); }
        catch (Exception ex) { Log.Error("Reading the data again failed", ex); }
        foreach (var item in Items) item.Reset();
        Progress = 0;
        IsDone = false;
        Overall = CheckState.Running;
        await RunAsync();
    }

    /// <summary>The snapshot is only replaced once the user moves on, so "Check again" keeps comparing with the last session.</summary>
    [RelayCommand]
    private void Continue()
    {
        if (!IsDone || _closed) return;
        _closed = true;
        DataIntegrity.Complete();
        Finished?.Invoke();
    }

    [RelayCommand] private void OpenDataFolder() => Ui.OpenPath(AppPaths.Root);
    [RelayCommand] private void OpenLogs() => Ui.OpenPath(AppPaths.Logs);

    // ---- Help page ----

    /// <summary>The help page for one problem, or null while the results are shown.</summary>
    [ObservableProperty] private ProblemHelpViewModel? _help;
    public bool IsHelpOpen => Help != null;
    partial void OnHelpChanged(ProblemHelpViewModel? value) => OnPropertyChanged(nameof(IsHelpOpen));

    [RelayCommand]
    private void ShowHelp(CheckProblem? problem)
    {
        if (problem == null) return;
        var check = Items.FirstOrDefault(i => i.Problems.Contains(problem))?.Title ?? "";
        Help = new ProblemHelpViewModel(this, check, problem);
    }

    /// <summary>The bottom "How to fix" button: the first error, or the first note when there are no errors.</summary>
    [RelayCommand]
    private void ShowFirstHelp() =>
        ShowHelp(Items.SelectMany(i => i.Problems).OrderByDescending(p => p.IsError).FirstOrDefault());

    [RelayCommand] private void CloseHelp() => Help = null;

    internal void RunAction(GuideAction action)
    {
        switch (action.Kind)
        {
            case GuideActionKind.OpenPath when action.Path != null: Ui.OpenPath(action.Path); break;
            case GuideActionKind.OpenRecycleBin when OperatingSystem.IsWindows():
                try { System.Diagnostics.Process.Start("explorer.exe", "shell:RecycleBinFolder"); } catch { }
                break;
            case GuideActionKind.OpenReleases: Ui.OpenUrl(Updater.ReleasesPage); break;
            case GuideActionKind.OpenLogs: Ui.OpenPath(AppPaths.Logs); break;
            case GuideActionKind.CheckAgain: _ = CheckAgain(); break;
            // These pages are behind this screen: it steps aside for them and stays reachable from the header.
            case GuideActionKind.OpenStorageSettings: StepAway(() => MainViewModel.Instance.OpenSettings("storage")); break;
            case GuideActionKind.OpenSettings: StepAway(() => MainViewModel.Instance.OpenSettings("launcher")); break;
            case GuideActionKind.OpenProfile: StepAway(() => MainViewModel.Instance.Nav = "profile"); break;
        }
    }

    /// <summary>True while the user is on a page the check sent them to; the check isn't finished and its baseline is kept.</summary>
    [ObservableProperty] private bool _isAway;

    private void StepAway(Action open)
    {
        if (!IsDone || _closed) return;
        IsAway = true;
        open();
    }

    /// <summary>Back from a page the check sent the user to: the checks run again, since something may have been fixed there.</summary>
    [RelayCommand]
    private async Task Return()
    {
        if (!IsAway || _closed) return;
        IsAway = false;
        await CheckAgain();
    }
}

/// <summary>
/// "How to fix" page for one problem. The ways to get more help open one after another: first the steps to try, then (after
/// "This didn't help") a prompt to copy into any AI assistant, and only after the prompt was copied, a GitHub bug report.
/// </summary>
public partial class ProblemHelpViewModel : ObservableObject
{
    private readonly StartupCheckViewModel _owner;

    public ProblemHelpViewModel(StartupCheckViewModel owner, string check, CheckProblem problem)
    {
        _owner = owner;
        Check = check;
        Problem = problem;
        Guide = CheckGuides.For(problem);
        Steps = Guide.Steps.Select((s, i) => new NumberedStep(i + 1, s)).ToList();
        Actions = Guide.Actions.Select(a => new GuideActionItem(a, owner)).ToList();
        AiPrompt = CheckGuides.AiPrompt(check, problem, Guide);
    }

    public string Check { get; }
    public CheckProblem Problem { get; }
    public FixGuide Guide { get; }
    public IReadOnlyList<NumberedStep> Steps { get; }
    public IReadOnlyList<GuideActionItem> Actions { get; }
    public bool HasActions => Actions.Count > 0;
    public CheckState State => Problem.IsError ? CheckState.Error : CheckState.Warning;
    public string AiPrompt { get; }

    /// <summary>The user said the steps didn't help: the AI prompt is shown.</summary>
    [ObservableProperty] private bool _showAi;
    /// <summary>The prompt was copied: reporting on GitHub becomes possible.</summary>
    [ObservableProperty] private bool _showReport;
    [ObservableProperty] private bool _copied;

    [RelayCommand] private void NotFixed() => ShowAi = true;

    [RelayCommand]
    private async Task CopyPrompt()
    {
        try
        {
            await Ui.Platform.SetClipboardTextAsync(AiPrompt);
            Copied = true;
            ShowReport = true;
        }
        catch (Exception ex)
        {
            Log.Error("Copying the AI prompt failed", ex);
            Dialogs.Toast(L.T("Couldn't copy to the clipboard. Select the text and copy it yourself."), true);
            ShowReport = true;
        }
    }

    [RelayCommand] private void Report() => Ui.OpenUrl(CheckGuides.IssueUrl(Check, Problem, Guide));
    [RelayCommand] private void OpenLogs() => Ui.OpenPath(AppPaths.Logs);
    [RelayCommand] private void Back() => _owner.CloseHelpCommand.Execute(null);
}

public record NumberedStep(int Number, string Text);

/// <summary>A guide button bound in the view.</summary>
public partial class GuideActionItem(GuideAction action, StartupCheckViewModel owner)
{
    public string Label => action.Label;
    public string Glyph => action.Glyph;
    [RelayCommand] private void Run() => owner.RunAction(action);
}
