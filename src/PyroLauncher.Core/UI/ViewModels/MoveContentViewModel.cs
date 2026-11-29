using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PyroLauncher.Content;
using PyroLauncher.Core;
using PyroLauncher.Instances;

namespace PyroLauncher.UI.ViewModels;

/// <summary>An instance or server pack that files can be copied or moved to.</summary>
public partial class MoveTargetRow : ObservableObject
{
    public Instance Instance { get; init; } = null!;
    public string Name => Instance.Name;
    public string Info => Instance.VersionText;
    public string Kind => Instance.IsServer ? L.T("Server pack") : L.T("Instance");
    /// <summary>Why it can't be picked, or null.</summary>
    public string? Blocked { get; init; }
    public bool CanPick => Blocked == null;
    [ObservableProperty] private bool _isPicked;
}

/// <summary>One file on the review screen.</summary>
public partial class MoveResultRow : ObservableObject
{
    public TransferItem Plan { get; init; } = null!;
    public string Name => Plan.Item.Name;
    public string? IconUrl => Plan.IconUrl;
    public object? Icon => Plan.Item.Icon;
    public string Initials => Plan.Item.Initials;
    public string Detail { get; init; } = "";
    public string? Warning { get; init; }
    public bool CanSelect => Plan.Kind != TransferKind.Unavailable;
    [ObservableProperty] private bool _isSelected;
}

/// <summary>
/// The whole "Copy to" flow in one window: pick a target, check versions, look for other versions, review, copy.
/// Files are copied unless <see cref="RemoveOriginal"/> is switched on, which turns it into a move.
/// It locks the rest of the launcher, so the only ways out are Cancel and finishing.
/// </summary>
public partial class MoveContentViewModel : ObservableObject, ILockingDialog
{
    private readonly Instance _source;
    private readonly ContentType _type;
    private readonly List<LocalItem> _items;
    private readonly CancellationTokenSource _cts = new();
    private List<TransferItem> _plan = [];
    private Instance? _target;
    private bool _closed;

    /// <summary>Completes when the window closes; true when at least one file was copied or moved.</summary>
    public TaskCompletionSource<bool> Result { get; } = new();
    private int _done;

    public List<MoveTargetRow> Targets { get; }
    public bool HasTargets => Targets.Count > 0;
    public List<string> Mismatched { get; private set; } = [];
    public List<MoveResultRow> Rows { get; private set; } = [];
    public List<string> Failures { get; private set; } = [];

    /// <summary>"target", "working", "mismatch", "review" or "done".</summary>
    [ObservableProperty] private string _step = "target";
    [ObservableProperty] private string _heading = "";
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private string _progressText = "";
    [ObservableProperty] private double _progress;
    [ObservableProperty] private bool _progressUnknown = true;
    [ObservableProperty] private bool _isCancelling;
    /// <summary>Off: copy. On: move. Can only be changed while picking the target.</summary>
    [ObservableProperty] private bool _removeOriginal;

    public bool IsTargetStep => Step == "target";
    public bool IsWorking => Step == "working";
    public bool IsMismatch => Step == "mismatch";
    public bool IsReview => Step == "review";
    public bool IsDone => Step == "done";
    public bool ShowCancel => Step != "done";
    public bool ShowMessage => Message.Length > 0;
    public bool CanContinue => Targets.Any(t => t.IsPicked);
    public int SelectedCount => Rows.Count(r => r.IsSelected);
    public string ContinueText => RemoveOriginal ? L.T("Move") : L.T("Copy");
    public string ApplyText => RemoveOriginal ? L.F("Move selected ({0})", SelectedCount) : L.F("Copy selected ({0})", SelectedCount);
    public bool CanApply => SelectedCount > 0;

    partial void OnStepChanged(string value)
    {
        foreach (var p in new[] { nameof(IsTargetStep), nameof(IsWorking), nameof(IsMismatch), nameof(IsReview), nameof(IsDone), nameof(ShowCancel) })
            OnPropertyChanged(p);
    }

    partial void OnMessageChanged(string value) => OnPropertyChanged(nameof(ShowMessage));

    public MoveContentViewModel(Instance source, ContentType type, IEnumerable<LocalItem> items)
    {
        _source = source;
        _type = type;
        _items = items.ToList();
        Targets = ContentTransfer.Targets(source, type).Select(i => new MoveTargetRow
        {
            Instance = i,
            Blocked = type == ContentType.Mod && i.Config.Loader == ModLoader.Vanilla ? L.T("Vanilla - no mods")
                : ContentTransfer.BusyReason(i),
        }).ToList();
        DescribeTargetStep();
    }

    private void DescribeTargetStep()
    {
        Heading = RemoveOriginal
            ? L.F("Move {0} from {1}", CountText(_items.Count), _source.Name)
            : L.F("Copy {0} from {1}", CountText(_items.Count), _source.Name);
        Message = _type == ContentType.Mod ? L.T("Pick an instance or server pack.") : L.T("Pick an instance.");
    }

    partial void OnRemoveOriginalChanged(bool value)
    {
        if (Step == "target") DescribeTargetStep();
        OnPropertyChanged(nameof(ContinueText));
        OnPropertyChanged(nameof(ApplyText));
    }

    private string TargetHeading => RemoveOriginal ? L.F("Move to {0}", _target!.Name) : L.F("Copy to {0}", _target!.Name);

    private static string CountText(int n) =>
        L.IsRu ? $"{n} {L.Plural(n, "файл", "файла", "файлов")}" : n == 1 ? "1 file" : $"{n} files";

    [RelayCommand]
    private void Pick(MoveTargetRow row)
    {
        if (!row.CanPick) return;
        foreach (var t in Targets) t.IsPicked = t == row;
        OnPropertyChanged(nameof(CanContinue));
    }

    private void Working(string heading, string text)
    {
        Heading = heading;
        Message = "";
        ProgressText = text;
        ProgressUnknown = true;
        Progress = 0;
        Step = "working";
    }

    /// <summary>Target picked: check the files fit it.</summary>
    [RelayCommand]
    private async Task Continue()
    {
        if (Step != "target" || Targets.FirstOrDefault(t => t.IsPicked) is not { } picked) return;
        _target = picked.Instance;
        if (ContentTransfer.BusyReason(_source) is { } busy) { Dialogs.Toast(L.F("{0}: {1}", _source.Name, busy), true); return; }
        try
        {
            Working(TargetHeading, L.T("Checking versions…"));
            _plan = await ContentTransfer.CheckAsync(_source, _type, _items, _target, _cts.Token);
            _cts.Token.ThrowIfCancellationRequested();

            var wrong = _plan.Where(p => p.Kind == TransferKind.Unavailable).ToList();
            if (wrong.Count > 0)
            {
                Mismatched = wrong.Select(p => p.Item.Name).ToList();
                OnPropertyChanged(nameof(Mismatched));
                Heading = L.T("Different version");
                Message = L.F("{0} uses {1}, but {2} uses {3}.", _source.Name, ContentTransfer.SetupText(_source, _type),
                              _target.Name, ContentTransfer.SetupText(_target, _type))
                          + " " + L.F("Not made for it: {0} of {1}.", wrong.Count, _plan.Count)
                          + " " + L.T("The launcher can look for versions that fit.");
                Step = "mismatch";
                return;
            }

            await ContentTransfer.FindExistingAsync(_plan, _type, _target, _cts.Token);
            // Nothing to decide: go straight away. Otherwise show what would be replaced.
            if (_plan.All(p => p.Existing.Count == 0)) await TransferAsync(_plan);
            else ShowReview();
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested) { Close(); }
        catch (Exception ex) { Fail(ex); }
    }

    /// <summary>The user chose to look for matching versions.</summary>
    [RelayCommand]
    private async Task Search()
    {
        if (Step != "mismatch" || _target == null) return;
        try
        {
            var wrong = _plan.Where(p => p.Kind == TransferKind.Unavailable).ToList();
            Working(TargetHeading, "");
            ProgressUnknown = false;
            for (var i = 0; i < wrong.Count; i++)
            {
                ProgressText = L.F("Looking for {0} ({1}/{2})…", wrong[i].Item.Name, i + 1, wrong.Count);
                Progress = (double)i / wrong.Count;
                await ContentTransfer.FindAsync(wrong[i], _type, _target, _cts.Token);
            }
            ProgressUnknown = true;
            ProgressText = L.T("Checking what's already there…");
            await ContentTransfer.FindExistingAsync(_plan, _type, _target, _cts.Token);
            _cts.Token.ThrowIfCancellationRequested();
            ShowReview();
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested) { Close(); }
        catch (Exception ex) { Fail(ex); }
    }

    private void ShowReview()
    {
        // Found versions first, the ones that need a closer look after them, and what wasn't found last.
        Rows = _plan.Select(ToRow).OrderBy(r => !r.CanSelect).ThenBy(r => r.Warning != null).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var r in Rows) r.PropertyChanged += (_, _) => SelectionChanged();
        OnPropertyChanged(nameof(Rows));
        SelectionChanged();
        Heading = TargetHeading;
        var notFound = Rows.Count(r => !r.CanSelect);
        Message = (RemoveOriginal
                      ? L.F("Choose what to move. Ticked files are removed from {0}; the rest stay there.", _source.Name)
                      : L.F("Choose what to copy. {0} keeps all its files.", _source.Name))
                  + (notFound > 0 ? " " + L.F("No fitting version: {0}.", notFound) : "")
                  + (_type == ContentType.Mod && Rows.Any(r => r.Plan.Kind == TransferKind.Replacement)
                      ? " " + L.T("Mods that new versions require are installed too.") : "");
        Step = "review";
    }

    private MoveResultRow ToRow(TransferItem p)
    {
        var have = p.Item.Version is { Length: > 0 } v ? v : p.Item.FileName;
        var detail = p.Kind switch
        {
            TransferKind.AsIs => L.F("{0} · works as it is", have),
            TransferKind.Replacement => $"{have} → {p.Version!.VersionNumber} · {(p.Version.Source == ContentSource.Modrinth ? "Modrinth" : "CurseForge")}",
            _ => p.Problem ?? "",
        };
        var warnings = new List<string>();
        if (p.Kind != TransferKind.Unavailable)
        {
            if (p.FoundByName) warnings.Add(L.F("Found by name: \"{0}\". Check it's the same one.", p.Title));
            if (p.Existing.Count > 0) warnings.Add(L.F("Replaces {0}, already there.", string.Join(", ", p.Existing.Select(e => e.FileName))));
        }
        return new MoveResultRow
        {
            Plan = p,
            Detail = detail,
            Warning = warnings.Count > 0 ? string.Join(" ", warnings) : null,
            // Anything that guesses or overwrites is left for the user to tick.
            IsSelected = p.Kind != TransferKind.Unavailable && warnings.Count == 0,
        };
    }

    private void SelectionChanged()
    {
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(ApplyText));
        OnPropertyChanged(nameof(CanApply));
    }

    [RelayCommand] private void SelectAll() { foreach (var r in Rows.Where(r => r.CanSelect)) r.IsSelected = true; }
    [RelayCommand] private void SelectNone() { foreach (var r in Rows) r.IsSelected = false; }

    [RelayCommand]
    private async Task Apply()
    {
        if (Step != "review" || !CanApply) return;
        try { await TransferAsync(Rows.Where(r => r.IsSelected).Select(r => r.Plan).ToList()); }
        catch (Exception ex) { Fail(ex); }
    }

    private async Task TransferAsync(List<TransferItem> plan)
    {
        Working(TargetHeading, "");
        var target = _target!;
        ProgressUnknown = false;
        var failures = new List<string>();
        // Files used as they are go first, so downloads see them and don't fetch the same mod again as a dependency.
        var ordered = plan.OrderBy(p => p.Kind != TransferKind.AsIs).ToList();
        for (var i = 0; i < ordered.Count && !_cts.IsCancellationRequested; i++)
        {
            var p = ordered[i];
            var name = p.Item.Name;
            ProgressText = RemoveOriginal
                ? L.F("Moving {0} ({1}/{2})…", name, i + 1, ordered.Count)
                : L.F("Copying {0} ({1}/{2})…", name, i + 1, ordered.Count);
            Progress = (double)i / ordered.Count;
            try
            {
                await ContentTransfer.TransferAsync(_source, _type, p, target, RemoveOriginal, _cts.Token);
                _done++;
            }
            catch (Exception ex) when (!_cts.IsCancellationRequested)
            {
                Log.Warn($"{(RemoveOriginal ? "Moving" : "Copying")} {name} to {target.Name} failed: {ex.Message}");
                failures.Add(L.F("{0}: {1}", name, ex.Message));
            }
            catch (Exception) { /* cancelled: the summary below says how far it got */ }
        }

        var summary = RemoveOriginal
            ? L.F("Moved {0} of {1} to {2}.", _done, ordered.Count, target.Name)
            : L.F("Copied {0} of {1} to {2}.", _done, ordered.Count, target.Name);
        // Close by itself when all went well, unless another window has appeared on top in the meantime.
        if (failures.Count == 0 && !_cts.IsCancellationRequested && Dialogs.IsTop(this))
        {
            Dialogs.Toast(summary);
            Close();
            return;
        }
        Failures = failures;
        OnPropertyChanged(nameof(Failures));
        Heading = _cts.IsCancellationRequested ? L.T("Cancelled")
            : failures.Count == 0 ? L.T("Done")
            : RemoveOriginal ? L.T("Some files weren't moved") : L.T("Some files weren't copied");
        Message = summary + (RemoveOriginal && _done < ordered.Count ? " " + L.T("The rest stayed where they were.") : "");
        Step = "done";
    }

    private void Fail(Exception ex)
    {
        Log.Error($"{(RemoveOriginal ? "Moving" : "Copying")} content failed", ex);
        Heading = RemoveOriginal ? L.T("Couldn't move the files") : L.T("Couldn't copy the files");
        Message = ex.Message;
        Step = "done";
    }

    [RelayCommand]
    private void Cancel()
    {
        _cts.Cancel();
        // While something is running it stops at a safe point and then closes or reports.
        if (Step == "working") IsCancelling = true;
        else Close();
    }

    [RelayCommand]
    private void Close()
    {
        if (_closed) return;
        _closed = true;
        Dialogs.Dismiss(this);
        Result.TrySetResult(_done > 0);
    }
}
