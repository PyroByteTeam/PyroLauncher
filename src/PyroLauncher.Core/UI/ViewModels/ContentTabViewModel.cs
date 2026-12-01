using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PyroLauncher.Content;
using PyroLauncher.Core;
using PyroLauncher.Instances;

namespace PyroLauncher.UI.ViewModels;

/// <summary>
/// Mods / resource packs / shader packs: a list (or icon grid) on the left and, when something is selected,
/// its details on the right so you can switch between items without leaving the page.
/// </summary>
public partial class ContentTabViewModel : ObservableObject
{
    public Instance Instance { get; }
    public ContentType Type { get; }
    public ContentList List { get; }

    public ObservableCollection<LocalItem> Installed => List.Items;
    public ICollectionView InstalledView { get; }
    public ObservableCollection<ProjectSummary> Suggestions { get; } = [];

    [ObservableProperty] private string _query = "";
    [ObservableProperty] private bool _showInstalled = true;
    [ObservableProperty] private bool _showOnline = true;
    /// <summary>Folds the installed section so online results are easy to reach on big lists.</summary>
    [ObservableProperty] private bool _installedCollapsed;
    /// <summary>Source filter, applies to both sections. None ticked = any source.</summary>
    [ObservableProperty] private bool _srcModrinth;
    [ObservableProperty] private bool _srcCurseForge;
    [ObservableProperty] private bool _srcLocal;
    [ObservableProperty] private bool _isSearching;
    [ObservableProperty] private string? _searchWarning;
    [ObservableProperty] private bool _canLoadMore;
    [ObservableProperty] private ProjectDetailViewModel? _detail;
    [ObservableProperty] private string? _busyText;

    private CancellationTokenSource? _searchCts;
    private int _page;
    private object? _selected;

    public string Title => Type.Display();
    public string DropHint => L.F("Drop {0} here to add them", Type.Display().ToLower());
    public bool IsMods => Type == ContentType.Mod;
    public bool IsGrid => SettingsService.Current.ContentListStyle == ContentListStyle.Grid;
    public bool IsUnsupported => Type == ContentType.Mod && Instance.Config.Loader == ModLoader.Vanilla;
    public bool HasDetail => Detail != null;
    public string ToggleTooltip => Type switch
    {
        ContentType.Mod => L.T("Load this mod on launch"),
        ContentType.ResourcePack => L.T("Active in game"),
        _ => L.T("Use this shader pack (only one at a time)"),
    };
    public string SearchPlaceholder => (ShowInstalled, ShowOnline) switch
    {
        (true, true) => CurseForgeApi.HasKey
            ? L.F("Search your {0} and Modrinth / CurseForge…", Type.Display().ToLower())
            : L.F("Search your {0} and Modrinth…", Type.Display().ToLower()),
        (false, true) => CurseForgeApi.HasKey ? L.T("Search Modrinth and CurseForge…") : L.T("Search Modrinth…"),
        _ => L.F("Filter installed {0}…", Type.Display().ToLower()),
    };
    public string EmptyText => Type switch
    {
        ContentType.Mod => L.T("No mods installed yet. Search above to find some on Modrinth and CurseForge."),
        ContentType.ResourcePack => L.T("No resource packs yet. Search above to find some online."),
        _ => L.T("No shader packs yet. You'll need a shader mod like Iris or Oculus to use them."),
    };
    public string CountText => Type switch
    {
        ContentType.Mod => L.F("{0} installed · {1} enabled", Installed.Count, List.EnabledCount),
        ContentType.ResourcePack => L.F("{0} installed · {1} active", Installed.Count, List.EnabledCount),
        _ => $"{Installed.Count} installed · {(List.ActiveShader != null ? "using " + List.ActiveShader : L.T("shaders off"))}",
    };

    public ContentTabViewModel(Instance inst, ContentType type)
    {
        Instance = inst;
        Type = type;
        List = ContentStore.Get(inst, type);
        _dateMode = DateModes[0];
        InstalledView = new ListCollectionView(List.Items) { Filter = FilterInstalled };
        Shown = new IncrementalCollection(InstalledView);
        _installedMatchCount = Installed.Count;
        ((INotifyPropertyChanged)Shown).PropertyChanged += OnShownPropertyChanged;
        List.PropertyChanged += OnListPropertyChanged;
        List.Items.CollectionChanged += OnItemsChanged;
        List.Refreshed += OnListRefreshed;
        SettingsService.AppearanceChanged += OnSettingsChanged;
        WatchChecks();
        MarkClientOnly();
        UpdateLoading();
        // Items are cached per instance, so update results from an earlier visit are still on them.
        _updatesCount = Installed.Count(i => i.HasUpdate);

        Instance.Config.OnlineHidden ??= [];
        _showOnline = !Instance.Config.OnlineHidden.Contains(Type.ToString());
        _ = LoadCategoriesAsync();
        RefreshOnline(force: true);
        UpdateFilterState();
    }

    private void OnListPropertyChanged(object? s, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ContentList.EnabledCount) or nameof(ContentList.ActiveShader)) { OnPropertyChanged(nameof(CountText)); OnPropertyChanged(nameof(InstalledHeaderText)); }
        else if (e.PropertyName is nameof(ContentList.IsLoading)) UpdateLoading();
    }

    private void OnItemsChanged(object? s, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(ShowEmpty));
        InstalledMatchCount = InstalledView.Cast<object>().Count();
        OnPropertyChanged(nameof(InstalledHeaderText));
        WatchChecks();
    }

    private void OnShownPropertyChanged(object? s, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(IncrementalCollection.IsFilling)) UpdateLoading();
    }

    /// <summary>Rows actually shown: filled in chunks so big lists don't block the page from appearing.</summary>
    public IncrementalCollection Shown { get; }
    /// <summary>Only the visible layout gets the rows, so the hidden one doesn't build hundreds of controls.</summary>
    public IncrementalCollection? ListSource => IsGrid ? null : Shown;
    public IncrementalCollection? GridSource => IsGrid ? Shown : null;
    public bool ShowEmpty => Installed.Count == 0 && !List.IsLoading;

    /// <summary>Loading indicator, shown only when scanning / filling takes longer than half a second.</summary>
    [ObservableProperty] private bool _showLoading;
    private CancellationTokenSource? _loadingDelay;

    private void UpdateLoading()
    {
        OnPropertyChanged(nameof(ShowEmpty));
        var busy = List.IsLoading || Shown.IsFilling;
        if (!busy)
        {
            _loadingDelay?.Cancel();
            _loadingDelay = null;
            ShowLoading = false;
            return;
        }
        if (_loadingDelay != null || ShowLoading) return;
        var cts = _loadingDelay = new CancellationTokenSource();
        _ = Task.Delay(500, cts.Token).ContinueWith(t =>
        {
            if (!t.IsCanceled) Ui.Post(() => { if (_loadingDelay == cts) { _loadingDelay = null; ShowLoading = List.IsLoading || Shown.IsFilling; } });
        }, TaskScheduler.Default);
    }

    private readonly HashSet<LocalItem> _watched = [];
    [ObservableProperty] private int _checkedCount;
    public bool HasChecked => CheckedCount > 0;
    public int CheckedUpdates => Installed.Count(i => i.IsChecked && i.HasUpdate);
    partial void OnCheckedCountChanged(int value)
    {
        OnPropertyChanged(nameof(HasChecked));
        OnPropertyChanged(nameof(CheckedUpdates));
    }

    private void WatchChecks()
    {
        foreach (var gone in _watched.Where(w => !Installed.Contains(w)).ToList())
        {
            gone.PropertyChanged -= OnItemCheckChanged;
            _watched.Remove(gone);
        }
        foreach (var i in Installed)
            if (_watched.Add(i)) i.PropertyChanged += OnItemCheckChanged;
        CheckedCount = Installed.Count(i => i.IsChecked);
    }

    private void OnItemCheckChanged(object? s, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LocalItem.IsChecked)) CheckedCount = Installed.Count(i => i.IsChecked);
        else if (e.PropertyName is nameof(LocalItem.HasUpdate)) OnPropertyChanged(nameof(CheckedUpdates));
    }

    private List<LocalItem> Checked => Installed.Where(i => i.IsChecked).ToList();

    [RelayCommand]
    private void SelectAllVisible()
    {
        foreach (var i in InstalledView.Cast<LocalItem>()) i.IsChecked = true;
    }

    [RelayCommand]
    private void ClearChecked()
    {
        foreach (var i in Installed) i.IsChecked = false;
    }

    [RelayCommand]
    private void BulkEnable(string on)
    {
        var value = on == "true";
        var items = Checked;
        if (Type == ContentType.ShaderPack && value)
        {
            // Only one shader pack can be active.
            if (items.Count > 0) items[^1].IsEnabled = true;
            return;
        }
        foreach (var i in items) i.IsEnabled = value;
    }

    [RelayCommand]
    private async Task BulkUpdate()
    {
        var list = Checked.Where(i => i.HasUpdate).ToList();
        if (list.Count == 0) { Dialogs.Toast(L.T("None of the selected items has a known update - run Check for updates first.")); return; }
        int ok = 0;
        foreach (var item in list)
        {
            BusyText = L.F("Updating {0} ({1}/{2})…", item.Name, ok + 1, list.Count);
            try
            {
                await ContentService.InstallAsync(Instance, Type, item.Update!, item.Ref?.Title ?? item.Name, item.Ref?.IconUrl, item, null, CancellationToken.None);
                ok++;
            }
            catch (Exception ex) { Dialogs.Toast(L.F("{0}: {1}", item.Name, ex.Message), true); }
        }
        BusyText = null;
        Dialogs.Toast(L.F("Updated {0} of {1}", ok, list.Count));
        await List.RefreshAsync();
        UpdatesCount = Installed.Count(i => i.HasUpdate);
    }

    [RelayCommand]
    private async Task BulkMove()
    {
        var items = Checked;
        if (items.Count == 0) return;
        if (BusyText != null) { Dialogs.Toast(L.T("Wait for the current installs or updates to finish first.")); return; }
        if (ContentTransfer.BusyReason(Instance) is { } busy) { Dialogs.Toast(L.F("{0}: {1}", Instance.Name, busy), true); return; }
        if (ContentTransfer.Targets(Instance, Type).Count == 0)
        {
            Dialogs.Toast(Type == ContentType.Mod ? L.T("There's no other instance or server pack to copy to.") : L.T("There's no other instance to copy to."));
            return;
        }

        var vm = new MoveContentViewModel(Instance, Type, items);
        Dialogs.Show(vm);
        if (!await vm.Result.Task) return;
        await List.RefreshAsync();
        if (Detail?.Installed is { } d && !Installed.Contains(d)) CloseDetail();
        UpdatesCount = Installed.Count(i => i.HasUpdate);
    }

    [RelayCommand]
    private async Task BulkDelete()
    {
        var items = Checked;
        if (items.Count == 0) return;
        var names = string.Join("\n", items.Take(12).Select(i => "• " + i.Name)) + (items.Count > 12 ? L.F("\n…and {0} more", items.Count - 12) : "");
        if (!await Dialogs.ConfirmAsync(L.F("Delete selected ({0})", items.Count),
                L.F("These files will be deleted from the instance:\n\n{0}", names), L.T("Delete"), true)) return;
        int failed = 0;
        foreach (var i in items)
        {
            try
            {
                if (i.IsEnabled && Type != ContentType.Mod) i.IsEnabled = false;
                ContentService.Delete(Instance, i);
                if (Detail?.Installed == i) CloseDetail();
            }
            catch { failed++; }
        }
        if (failed > 0) Dialogs.Toast(L.F("{0} file(s) could not be deleted (in use?).", failed), true);
        await List.RefreshAsync();
    }

    /// <summary>Stops listening to the shared list (the list itself stays cached for fast reopening).</summary>
    public void Detach()
    {
        List.PropertyChanged -= OnListPropertyChanged;
        List.Items.CollectionChanged -= OnItemsChanged;
        List.Refreshed -= OnListRefreshed;
        SettingsService.AppearanceChanged -= OnSettingsChanged;
        foreach (var w in _watched) w.PropertyChanged -= OnItemCheckChanged;
        _watched.Clear();
        (InstalledView as ListCollectionView)?.DetachFromSourceCollection();
        ((INotifyPropertyChanged)Shown).PropertyChanged -= OnShownPropertyChanged;
        Shown.Detach();
        _loadingDelay?.Cancel();
    }

    /// <summary>Called by the instance page when appearance settings change.</summary>
    public void OnAppearanceChanged()
    {
        OnPropertyChanged(nameof(IsGrid));
        OnPropertyChanged(nameof(ListSource));
        OnPropertyChanged(nameof(GridSource));
    }

    public bool IsServer => Instance.IsServer;
    public int ClientOnlyCount => Installed.Count(i => i.IsClientOnly && i.IsEnabled);

    /// <summary>On server packs, flags mods that only belong on the client. Items are cached with the list, so only mods whose
    /// side isn't known yet are looked up.</summary>
    private async void MarkClientOnly()
    {
        if (!Instance.IsServer || Type != ContentType.Mod) return;
        await ResolveSidesAsync();
        OnPropertyChanged(nameof(ClientOnlyCount));
    }

    /// <summary>Looks up the client / server side of mods whose side isn't known yet (cached with the list).</summary>
    private async Task ResolveSidesAsync()
    {
        var todo = Installed.Where(i => !i.SideResolved).ToList();
        if (todo.Count == 0) return;
        try
        {
            var sides = await Servers.ModSides.ResolveAsync(todo);
            foreach (var (item, side) in sides)
            {
                item.Side = side;
                // The client-only warning badge only matters on server packs.
                if (Instance.IsServer) item.IsClientOnly = side == Servers.ModSide.Client;
                // Unknown may still resolve later (the mod gets identified, or the lookup was offline).
                item.SideResolved = side != Servers.ModSide.Unknown;
            }
        }
        catch (Exception ex) { Log.Warn($"Mod side lookup failed: {ex.Message}"); }
    }

    private void OnListRefreshed()
    {
        UpdatesCount = Installed.Count(i => i.HasUpdate);
        MarkClientOnly();
        UpdateLoading();
        if (StatusFilter != "all" || NeedsMetadata) RefreshInstalled();
        if (NeedsMetadata) _ = EnsureMetadataAsync();
        if (ShowOnline) FilterSuggestions();
        // Keep the details pane pointing at the (possibly re-created) installed item.
        if (Detail?.Installed is { } d && !Installed.Contains(d))
            Detail.Installed = Detail.ProjectId != null ? FindInstalled(Detail.Source, Detail.ProjectId) : null;
    }

    public void RefreshIfStale() { if (!List.IsWatching) _ = List.RefreshAsync(); }

    [RelayCommand]
    private Task Refresh() => List.RefreshAsync();

    [ObservableProperty] private string _statusFilter = "all";
    [ObservableProperty] private SearchSort _sort = SearchSort.Relevance;
    [ObservableProperty] private string _category = AnyCategory;
    [ObservableProperty] private FilterOption _side = SideAny;
    [ObservableProperty] private int _updatesCount;
    [ObservableProperty] private bool _isCheckingUpdates;
    [ObservableProperty] private string? _updateStatus;
    [ObservableProperty] private int _installedMatchCount;
    /// <summary>Shown while categories / sides of installed items are being looked up for a filter.</summary>
    [ObservableProperty] private bool _isLookingUpMetadata;
    public const string AnyCategory = "All categories";
    public ObservableCollection<string> Categories { get; } = [AnyCategory];
    public List<SearchSort> Sorts { get; } = [SearchSort.Relevance, SearchSort.Downloads, SearchSort.Newest, SearchSort.Updated];

    public record FilterOption(string Id, string Text)
    {
        public override string ToString() => Text;
    }
    private static readonly FilterOption SideAny = new("any", L.T("Any side"));
    public List<FilterOption> Sides { get; } = [SideAny, new("client", L.T("Client")), new("server", L.T("Server"))];
    public List<FilterOption> StatusOptions => [new("all", L.T("Any")), new("enabled", EnabledFilterText), new("disabled", DisabledFilterText), new("updates", L.T("Has update"))];
    public string EnabledFilterText => Type == ContentType.Mod ? L.T("Enabled") : L.T("Active");
    public string DisabledFilterText => Type == ContentType.Mod ? L.T("Disabled") : L.T("Inactive");
    private bool _categoriesLoaded;

    public ObservableCollection<FilterOption> ActiveFilters { get; } = [];
    public bool HasActiveFilters => ActiveFilters.Count > 0;

    private bool AnySource => SrcModrinth || SrcCurseForge || SrcLocal;
    /// <summary>Status and date only describe installed files, so online results are hidden while one of them is on.</summary>
    public bool InstalledOnlyFilterOn => StatusFilter != "all" || IsDateFiltering;
    /// <summary>Only "Local file" is ticked as a source: nothing online can match.</summary>
    private bool OnlyLocalSource => AnySource && !SrcModrinth && !SrcCurseForge;
    public bool OnlineActive => ShowOnline && !InstalledOnlyFilterOn && !OnlyLocalSource && !IsUnsupported;
    public bool ShowOnlineHiddenNote => ShowOnline && !IsUnsupported && (InstalledOnlyFilterOn || OnlyLocalSource);
    public string OnlineHiddenText => InstalledOnlyFilterOn
        ? L.T("Online results are hidden while a Status or Date filter is on, because those only apply to installed items.")
        : L.T("Online results are hidden because only \"Local file\" is ticked under Source.");
    public bool ShowInstalledList => ShowInstalled && !InstalledCollapsed;
    public string InstalledHeaderText => InstalledMatchCount == Installed.Count
        ? CountText
        : L.F("{0} of {1} match", InstalledMatchCount, Installed.Count);
    private bool NeedsCategories => Category != AnyCategory;
    private bool NeedsSides => IsMods && Side.Id != "any";
    private bool NeedsMetadata => NeedsCategories || NeedsSides;
    private SourceFilter OnlineSource => SrcModrinth == SrcCurseForge ? SourceFilter.All : SrcModrinth ? SourceFilter.Modrinth : SourceFilter.CurseForge;

    partial void OnStatusFilterChanged(string value) => OnInstalledOnlyFilterChanged();
    partial void OnSortChanged(SearchSort value) => RefreshOnline();
    partial void OnCategoryChanged(string value) => OnSharedFilterChanged();
    partial void OnSideChanged(FilterOption value) => OnSharedFilterChanged();
    partial void OnSrcModrinthChanged(bool value) => OnSharedFilterChanged();
    partial void OnSrcCurseForgeChanged(bool value) => OnSharedFilterChanged();
    partial void OnSrcLocalChanged(bool value) => OnSharedFilterChanged();

    partial void OnShowInstalledChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowInstalledList));
        OnPropertyChanged(nameof(SearchPlaceholder));
        // At least one section stays visible.
        if (!value && !ShowOnline) ShowOnline = true;
    }

    partial void OnShowOnlineChanged(bool value)
    {
        OnPropertyChanged(nameof(SearchPlaceholder));
        var hidden = Instance.Config.OnlineHidden;
        hidden.Remove(Type.ToString());
        if (!value) hidden.Add(Type.ToString());
        Instance.Save();
        if (!value && !ShowInstalled) ShowInstalled = true;
        RefreshOnline(force: true);
    }

    partial void OnInstalledCollapsedChanged(bool value) => OnPropertyChanged(nameof(ShowInstalledList));
    partial void OnInstalledMatchCountChanged(int value)
    {
        OnPropertyChanged(nameof(InstalledHeaderText));
        OnPropertyChanged(nameof(NoInstalledMatches));
    }
    public bool NoInstalledMatches => InstalledMatchCount == 0 && Installed.Count > 0;

    private void OnSharedFilterChanged()
    {
        if (NeedsMetadata) _ = EnsureMetadataAsync();
        RefreshInstalled();
        RefreshOnline();
    }

    private void OnInstalledOnlyFilterChanged()
    {
        RefreshInstalled();
        // Online results only change when they get hidden or shown again.
        if (OnlineActive != _onlineWasActive) RefreshOnline(force: true);
        else UpdateFilterState();
    }

    private void RefreshInstalled()
    {
        InstalledView.Refresh();
        InstalledMatchCount = InstalledView.Cast<object>().Count();
        UpdateFilterState();
    }

    private bool _onlineWasActive;

    /// <summary>Runs the online search again, or clears it while online results are hidden.</summary>
    private void RefreshOnline(int delayMs = 0, bool force = false)
    {
        var active = OnlineActive;
        var changed = active != _onlineWasActive;
        _onlineWasActive = active;
        UpdateFilterState();
        if (active) { if (changed || !force || Suggestions.Count == 0) DebouncedSearch(delayMs); }
        else if (changed || force)
        {
            _searchCts?.Cancel();
            Suggestions.Clear();
            SearchWarning = null;
            CanLoadMore = false;
            IsSearching = false;
        }
    }

    private void UpdateFilterState()
    {
        OnPropertyChanged(nameof(InstalledOnlyFilterOn));
        OnPropertyChanged(nameof(OnlineActive));
        OnPropertyChanged(nameof(ShowOnlineHiddenNote));
        OnPropertyChanged(nameof(OnlineHiddenText));
        OnPropertyChanged(nameof(InstalledHeaderText));

        ActiveFilters.Clear();
        if (StatusFilter != "all") ActiveFilters.Add(new("status", L.F("Status: {0}", StatusOptions.First(o => o.Id == StatusFilter).Text)));
        if (SrcModrinth) ActiveFilters.Add(new("src:mr", L.F("Source: {0}", "Modrinth")));
        if (SrcCurseForge) ActiveFilters.Add(new("src:cf", L.F("Source: {0}", "CurseForge")));
        if (SrcLocal) ActiveFilters.Add(new("src:local", L.F("Source: {0}", L.T("Local file"))));
        if (NeedsCategories) ActiveFilters.Add(new("category", L.F("Category: {0}", Category)));
        if (NeedsSides) ActiveFilters.Add(new("side", L.F("Side: {0}", Side.Text)));
        if (IsDateFiltering) ActiveFilters.Add(new("date", DateMode?.Text ?? ""));
        OnPropertyChanged(nameof(HasActiveFilters));
    }

    [RelayCommand]
    private void RemoveFilter(FilterOption f)
    {
        switch (f.Id)
        {
            case "status": StatusFilter = "all"; break;
            case "src:mr": SrcModrinth = false; break;
            case "src:cf": SrcCurseForge = false; break;
            case "src:local": SrcLocal = false; break;
            case "category": Category = AnyCategory; break;
            case "side": Side = SideAny; break;
            case "date": ClearDateFilter(); break;
        }
    }

    [RelayCommand]
    private void ClearFilters()
    {
        StatusFilter = "all";
        SrcModrinth = SrcCurseForge = SrcLocal = false;
        Category = AnyCategory;
        Side = SideAny;
        ClearDateFilter();
    }

    [RelayCommand]
    private void ShowOnlineAnyway()
    {
        StatusFilter = "all";
        ClearDateFilter();
        if (OnlyLocalSource) SrcLocal = false;
    }

    [RelayCommand]
    private void ToggleInstalledCollapsed() => InstalledCollapsed = !InstalledCollapsed;

    private bool _identifyTried;
    private bool _metadataPending;

    /// <summary>Category and side filters need project data for installed files: matched by hash once, then looked up.</summary>
    private async Task EnsureMetadataAsync()
    {
        // A filter picked while a lookup runs is handled by the running lookup's next pass.
        _metadataPending = true;
        if (IsLookingUpMetadata) return;
        IsLookingUpMetadata = true;
        try
        {
            while (_metadataPending)
            {
                _metadataPending = false;
                if (!_identifyTried)
                {
                    _identifyTried = true;
                    try { await ContentService.IdentifyAsync(Instance, Installed.ToList(), CancellationToken.None); }
                    catch (Exception ex) { Log.Warn($"Identify failed: {ex.Message}"); }
                }
                if (NeedsCategories) await ContentCategories.ResolveAsync(Installed.ToList());
                if (NeedsSides) await ResolveSidesAsync();
            }
        }
        finally { IsLookingUpMetadata = false; }
        RefreshInstalled();
    }

    private SearchFilters CurrentFilters => new(Sort,
        Category == AnyCategory ? null : Category,
        NeedsSides ? Side.Id : null);

    private async Task LoadCategoriesAsync()
    {
        if (_categoriesLoaded) return;
        _categoriesLoaded = true;
        try
        {
            foreach (var c in await ModrinthApi.GetCategoriesAsync(Type, CancellationToken.None))
                if (c != Instance.Config.Loader.LoaderSlug()) Categories.Add(c);
        }
        catch (Exception ex) { Log.Warn($"Categories failed: {ex.Message}"); _categoriesLoaded = false; }
    }

    private bool FilterInstalled(object o)
    {
        if (o is not LocalItem i) return true;
        switch (StatusFilter)
        {
            case "enabled" when !i.IsEnabled: return false;
            case "disabled" when i.IsEnabled: return false;
            case "updates" when !i.HasUpdate: return false;
        }
        if (!MatchesDate(i)) return false;
        if (AnySource && !(i.Ref == null ? SrcLocal : i.Ref.Source == ContentSource.Modrinth ? SrcModrinth : SrcCurseForge)) return false;
        // Items whose category or side isn't known (yet) don't match a category / side filter.
        if (NeedsCategories && !(i.Categories?.Contains(ContentCategories.Norm(Category)) ?? false)) return false;
        if (NeedsSides && !(i.Side == Servers.ModSide.Both || i.Side == (Side.Id == "client" ? Servers.ModSide.Client : Servers.ModSide.Server))) return false;
        if (string.IsNullOrWhiteSpace(Query)) return true;
        return i.Name.Contains(Query, StringComparison.OrdinalIgnoreCase)
               || i.FileName.Contains(Query, StringComparison.OrdinalIgnoreCase)
               || (i.ModId?.Contains(Query, StringComparison.OrdinalIgnoreCase) ?? false);
    }

    [RelayCommand]
    private async Task CheckUpdates()
    {
        IsCheckingUpdates = true;
        UpdateStatus = L.T("Checking for updates…");
        try
        {
            await ContentService.IdentifyAsync(Instance, Installed.ToList(), CancellationToken.None);
            await ContentService.FillVersionDatesAsync(Instance, Installed.ToList(), CancellationToken.None);
            var updates = await ContentService.CheckUpdatesAsync(Instance, Type, Installed.ToList(), CancellationToken.None);
            foreach (var i in Installed) i.Update = updates.GetValueOrDefault(i);
            UpdatesCount = updates.Count;
            UpdateStatus = updates.Count == 0 ? L.T("Everything is up to date.") : L.F("Updates available: {0}", updates.Count);
            if (updates.Count > 0) StatusFilter = "updates";
            var unlinked = Installed.Count(i => i.Ref == null);
            if (unlinked > 0) UpdateStatus += " · " + L.F("Not on Modrinth or CurseForge: {0}", unlinked);
        }
        catch (Exception ex) { UpdateStatus = L.F("Update check failed: {0}", ex.Message); }
        finally { IsCheckingUpdates = false; }
    }

    [RelayCommand]
    private async Task UpdateItem(LocalItem item)
    {
        if (item.Update == null) return;
        try
        {
            BusyText = L.F("Updating {0}…", item.Name);
            await ContentService.InstallAsync(Instance, Type, item.Update, item.Ref?.Title ?? item.Name, item.Ref?.IconUrl, item, null, CancellationToken.None);
            UpdatesCount = Math.Max(0, UpdatesCount - 1);
            await List.RefreshAsync();
        }
        catch (Exception ex) { Dialogs.Toast(L.F("{0}: {1}", item.Name, ex.Message), true); }
        finally { BusyText = null; }
    }

    [RelayCommand]
    private async Task UpdateAll()
    {
        var list = Installed.Where(i => i.HasUpdate).ToList();
        int ok = 0;
        foreach (var item in list)
        {
            BusyText = L.F("Updating {0} ({1}/{2})…", item.Name, ok + 1, list.Count);
            try
            {
                await ContentService.InstallAsync(Instance, Type, item.Update!, item.Ref?.Title ?? item.Name, item.Ref?.IconUrl, item, null, CancellationToken.None);
                ok++;
            }
            catch (Exception ex) { Dialogs.Toast(L.F("{0}: {1}", item.Name, ex.Message), true); }
        }
        BusyText = null;
        Dialogs.Toast(L.F("Updated {0} of {1}", ok, list.Count));
        UpdatesCount = 0;
        UpdateStatus = null;
        StatusFilter = "all";
        await List.RefreshAsync();
    }

    partial void OnQueryChanged(string value)
    {
        RefreshInstalled();
        RefreshOnline(400);
    }

    private async void DebouncedSearch(int delayMs = 400)
    {
        _searchCts?.Cancel();
        var cts = _searchCts = new CancellationTokenSource();
        try
        {
            if (delayMs > 0) await Task.Delay(delayMs, cts.Token);
            _page = 0;
            await SearchAsync(cts.Token, false);
        }
        catch (OperationCanceledException) { }
    }

    private async Task SearchAsync(CancellationToken ct, bool append)
    {
        if (IsUnsupported) return;
        IsSearching = true;
        try
        {
            var (results, warning) = await ContentService.SearchAsync(Query.Trim(), Type, Instance, OnlineSource, _page, ct, CurrentFilters);
            if (ct.IsCancellationRequested) return;
            if (!append) Suggestions.Clear();
            var installedIds = InstalledProjectIds();
            foreach (var r in results)
                if (!installedIds.Contains(r.Id) && Suggestions.All(s => s.Id != r.Id || s.Source != r.Source))
                    Suggestions.Add(r);
            SearchWarning = warning;
            CanLoadMore = results.Count >= 10;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { SearchWarning = ex.Message; }
        finally { if (!ct.IsCancellationRequested) IsSearching = false; }
    }

    private HashSet<string> InstalledProjectIds() => Installed.Where(i => i.Ref != null).Select(i => i.Ref!.ProjectId).ToHashSet();

    private void FilterSuggestions()
    {
        var ids = InstalledProjectIds();
        foreach (var s in Suggestions.Where(s => ids.Contains(s.Id)).ToList()) Suggestions.Remove(s);
    }

    [RelayCommand]
    private async Task LoadMore()
    {
        _page++;
        var cts = _searchCts ??= new CancellationTokenSource();
        await SearchAsync(cts.Token, true);
    }

    [RelayCommand]
    private void OpenFolder() => Dialogs.OpenPath(List.Folder);

    [RelayCommand]
    private async Task AddFiles()
    {
        var filter = Type == ContentType.Mod ? new FileFilter(L.T("Mods"), "*.jar") : new FileFilter(L.T("Packs"), "*.zip");
        var files = await Ui.Platform.PickFilesAsync(L.F("Add {0}", Type.Display().ToLower()), [filter]);
        if (files.Count == 0) return;
        await AddFilesAsync(files);
    }

    public async Task AddFilesAsync(IEnumerable<string> files)
    {
        Directory.CreateDirectory(List.Folder);
        int n = 0, skipped = 0;
        var added = new List<string>();
        foreach (var f in files)
        {
            var ext = Path.GetExtension(f).ToLowerInvariant();
            if (Type == ContentType.Mod ? ext != ".jar" : ext != ".zip") { skipped++; continue; }
            try
            {
                File.Copy(f, Path.Combine(List.Folder, Path.GetFileName(f)), true);
                added.Add($"{Type.Folder()}/{Path.GetFileName(f)}");
                n++;
            }
            catch (Exception ex) { Dialogs.Toast(L.F("{0}: {1}", Path.GetFileName(f), ex.Message), true); }
        }
        try { ContentIndex.TouchAll(Instance, added); }
        catch (Exception ex) { Log.Warn($"Recording content dates failed: {ex.Message}"); }
        if (n > 0) Dialogs.Toast(L.F("Added files: {0}", n));
        if (skipped > 0) Dialogs.Toast(L.F("Skipped {0} file(s): expected {1}", skipped, Type == ContentType.Mod ? ".jar" : ".zip"), true);
        await List.RefreshAsync();
    }

    [RelayCommand]
    private async Task Delete(LocalItem item)
    {
        if (!await Dialogs.ConfirmAsync(L.T("Remove file"), L.F("Delete \"{0}\" ({1}) from this instance?", item.Name, item.FileName), L.T("Delete"), true)) return;
        try
        {
            if (item.IsEnabled && Type != ContentType.Mod) item.IsEnabled = false;
            ContentService.Delete(Instance, item);
            if (Detail?.Installed == item) CloseDetail();
            await List.RefreshAsync();
        }
        catch (Exception ex) { Dialogs.Toast(L.F("Delete failed: {0}", ex.Message), true); }
    }

    [RelayCommand]
    private void Reveal(LocalItem item) => Dialogs.RevealInExplorer(item.FilePath);

    [RelayCommand]
    private void Toggle(LocalItem item) => item.IsEnabled = !item.IsEnabled;

    private void Select(object? item)
    {
        if (_selected is LocalItem a) a.IsSelected = false;
        if (_selected is ProjectSummary b) b.IsSelected = false;
        _selected = item;
        if (item is LocalItem c) c.IsSelected = true;
        if (item is ProjectSummary d) d.IsSelected = true;
    }

    [RelayCommand]
    private void OpenItem(LocalItem item)
    {
        Select(item);
        Detail = new ProjectDetailViewModel(this, item);
    }

    [RelayCommand]
    private void OpenProject(ProjectSummary p)
    {
        Select(p);
        Detail = new ProjectDetailViewModel(this, p);
    }

    [RelayCommand]
    private async Task QuickInstall(ProjectSummary p)
    {
        try
        {
            BusyText = L.F("Installing {0}…", p.Title);
            var versions = await ContentService.GetVersionsAsync(p.Source, p.Id, Type, Instance, true, CancellationToken.None);
            var v = versions.FirstOrDefault(x => x.ReleaseType == "release") ?? versions.FirstOrDefault();
            if (v == null)
            {
                Dialogs.Toast(L.F("{0} has no version for {1} {2}.", p.Title, Instance.Config.MinecraftVersion, Instance.LoaderText), true);
                return;
            }
            await ContentService.InstallAsync(Instance, Type, v, p.Title, p.IconUrl, null, null, CancellationToken.None);
            Dialogs.Toast(L.F("Installed {0} {1}", p.Title, v.VersionNumber));
            Suggestions.Remove(p);
            await List.RefreshAsync();
        }
        catch (Exception ex) { Dialogs.Toast(ex.Message, true); }
        finally { BusyText = null; }
    }

    [RelayCommand]
    private void CloseDetail()
    {
        Select(null);
        Detail = null;
    }

    partial void OnDetailChanged(ProjectDetailViewModel? value) => OnPropertyChanged(nameof(HasDetail));

    // ---- Date filter (installed items only) ----

    public record DateModeOption(string Id, string Text)
    {
        public override string ToString() => Text;
    }

    public const string DateAny = "any", DatePlatform = "platform", DateLauncher = "launcher";
    public static bool TrackDates => SettingsService.Current.TrackContentDates;

    /// <summary>"Updated in launcher" is only offered while the launcher records those dates.</summary>
    public List<DateModeOption> DateModes => TrackDates
        ? [new(DateAny, L.T("Any date")), new(DatePlatform, L.T("Released on platform")), new(DateLauncher, L.T("Updated in launcher"))]
        : [new(DateAny, L.T("Any date")), new(DatePlatform, L.T("Released on platform"))];

    [ObservableProperty] private DateModeOption? _dateMode;
    [ObservableProperty] private DateTime? _dateFrom;
    [ObservableProperty] private DateTime? _dateTo;
    private bool _datesFilled;

    public string DateModeId => DateMode?.Id ?? DateAny;
    public bool IsDateFiltering => DateModeId != DateAny;
    public bool ShowLauncherDates => TrackDates;

    partial void OnDateModeChanged(DateModeOption? value)
    {
        OnPropertyChanged(nameof(DateModeId));
        OnPropertyChanged(nameof(IsDateFiltering));
        if (value?.Id == DatePlatform && !_datesFilled) _ = FillDatesAsync();
        OnInstalledOnlyFilterChanged();
    }
    partial void OnDateFromChanged(DateTime? value) { if (IsDateFiltering) RefreshInstalled(); }
    partial void OnDateToChanged(DateTime? value) { if (IsDateFiltering) RefreshInstalled(); }

    /// <summary>Release dates of files installed before they were recorded are looked up once, the first time they're filtered by.</summary>
    private async Task FillDatesAsync()
    {
        _datesFilled = true;
        try
        {
            await ContentService.FillVersionDatesAsync(Instance, Installed.ToList(), CancellationToken.None);
            if (DateModeId == DatePlatform) RefreshInstalled();
        }
        catch (Exception ex) { Log.Warn($"Release date lookup failed: {ex.Message}"); _datesFilled = false; }
    }

    [RelayCommand]
    private void ClearDateFilter()
    {
        DateFrom = null;
        DateTo = null;
        DateMode = DateModes[0];
    }

    private bool MatchesDate(LocalItem i)
    {
        if (!IsDateFiltering) return true;
        var date = DateModeId == DateLauncher ? i.LauncherDate : i.PlatformDate;
        if (date == null) return false;
        var day = date.Value.ToLocalTime().Date;
        if (DateFrom is { } from && day < from.Date) return false;
        if (DateTo is { } to && day > to.Date) return false;
        return true;
    }

    private void OnSettingsChanged() => Ui.Post(() =>
    {
        OnPropertyChanged(nameof(DateModes));
        OnPropertyChanged(nameof(ShowLauncherDates));
        // The combo box gets a new list; keep the choice if it is still offered.
        var id = DateModeId;
        DateMode = DateModes.FirstOrDefault(m => m.Id == id) ?? DateModes[0];
        foreach (var i in Installed) i.NotifyDates();
    });

    public LocalItem? FindInstalled(ContentSource source, string projectId) =>
        Installed.FirstOrDefault(i => i.Ref != null && i.Ref.Source == source && i.Ref.ProjectId == projectId);
}
