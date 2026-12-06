using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;

namespace PyroLauncher.Installer;

public partial class MainWindow : Window
{
    private readonly InstalledInfo? _installed;
    private readonly Version? _payload;
    private string? _launchDir;
    private bool _busy;
    private string _launcherText = "";
    private readonly List<(InstallerCore.DataCategory cat, CheckBox box, TextBlock desc)> _dataBoxes = [];

    public MainWindow(bool uninstallMode, bool autoUpdate = false)
    {
        Loc.SetLanguage(Loc.SystemLanguage());
        InitializeComponent();
        // On small screens the options scroll instead of the window running off the screen.
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        _launcherText = InstallerCore.UserDataDir;
        LauncherBox.Text = _launcherText;
        _installed = InstallerCore.GetInstalled();
        _payload = InstallerCore.HasPayload ? InstallerCore.PayloadVersion() : null;
        VersionText.Text = "v" + ((_payload ?? _installed?.Version)?.ToString(3) ?? "dev");
        PathBox.Text = _installed?.Path ?? InstallerCore.DefaultInstallDir;
        // Installed: show where the data is. Fresh: a new data folder; kept data is offered through "Connect" (ticked when found).
        DataBox.Text = _installed != null ? Storage.InstancesDir : InstallerCore.UserDataDir;
        ConnectData.IsChecked = _installed == null && Storage.HasExistingData();
        ExistingBox.Text = Storage.ExistingDataDir;
        BuildLanguageBar();
        BuildDataOptions();
        ApplyTexts();
        Loc.Changed += ApplyTexts;
        ShowPage(uninstallMode ? UninstallPage : MainPage, animate: false);
        if (!uninstallMode && autoUpdate && _installed != null && InstallerCore.HasPayload) Loaded += async (_, _) => await AutoUpdateAsync(_installed.Path);
    }

    // ---- Language ----

    private void BuildLanguageBar()
    {
        foreach (var lang in Loc.Languages)
        {
            var b = new Button
            {
                Content = lang.Name, Tag = lang.Code, Style = (Style)FindResource("Ghost"),
                Padding = new Thickness(8, 5, 8, 5), FontSize = 11.5, FontFamily = (FontFamily)FindResource("MonoFont"),
                Margin = new Thickness(2, 0, 0, 0), Focusable = false,
            };
            b.Click += (_, _) => Loc.SetLanguage(lang.Code);
            LanguageBar.Children.Add(b);
        }
    }

    /// <summary>Texts built in code. XAML texts ({local:T}) update on their own.</summary>
    private void ApplyTexts()
    {
        foreach (Button b in LanguageBar.Children)
        {
            var active = (string)b.Tag == Loc.Language;
            b.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            b.Foreground = (Brush)FindResource(active ? "Fg" : "Dim");
        }

        UninstallInfo.Text = _installed == null
            ? Loc.T("PyroLauncher doesn't appear to be installed.")
            : Loc.F("Version {0} in {1}", _installed.Version.ToString(3), _installed.Path);
        var folders = string.Join(", ", Storage.DataFolders());
        UninstallExplain.Text = Loc.F("The program is always removed. Tick what else to delete from {0} - anything left unticked is kept, so a reinstall picks up where you left off.", folders);
        foreach (var (cat, box, desc) in _dataBoxes)
        {
            box.Content = Loc.T(cat.Title);
            desc.Text = Loc.T(cat.Description);
        }
        DataHint.Text = _installed != null
            ? Loc.T("Your existing instances and settings are kept. To move instances and game files to another folder, use Settings → Storage in the launcher.")
            : Loc.T("Instances, game files, Java and caches - the large part.");
        DescribeExisting();
        ShowBackupWarning();
        if (_progressTitle != null) ProgressTitle.Text = _progressTitle();
        if (_result != null) { DoneTitle.Text = _result.Value.Title(); DoneText.Text = _result.Value.Text(); }
        if (!_busy && ProgressPage.Visibility != Visibility.Visible && DonePage.Visibility != Visibility.Visible) SetupMain();
    }

    // ---- Main page ----

    private async Task AutoUpdateAsync(string dir)
    {
        StartWork(() => Loc.T("Updating…"));
        Exception? error = null;
        try { await InstallerCore.InstallAsync(dir, InstallerCore.HasDesktopShortcut, MakeProgress()); }
        catch (Exception ex) { error = ex; }
        await FinishWork(error == null);
        if (error == null)
        {
            StartLauncher(dir);
            Close();
            return;
        }
        ShowResult(false, () => Loc.T("Update failed"), () => error.Message, canLaunch: false);
    }

    private void SetupMain()
    {
        UninstallLink.Visibility = _installed != null ? Visibility.Visible : Visibility.Collapsed;
        LaunchButton.Visibility = _installed != null ? Visibility.Visible : Visibility.Collapsed;
        DataBox.IsEnabled = BrowseData.IsEnabled = _installed == null;
        ResetData.Visibility = _installed == null ? Visibility.Visible : Visibility.Collapsed;
        LauncherBox.IsEnabled = BrowseLauncher.IsEnabled = _installed == null;
        ResetLauncher.Visibility = ResetData.Visibility;
        ConnectPanel.Visibility = _installed == null ? Visibility.Visible : Visibility.Collapsed;
        var connect = _installed == null && ConnectData.IsChecked == true;
        ExistingPanel.Visibility = connect ? Visibility.Visible : Visibility.Collapsed;
        DataPanel.Visibility = connect ? Visibility.Collapsed : Visibility.Visible;
        // A fresh start has no data to keep, so nothing to back up.
        BackupPanel.Visibility = _installed != null || connect ? Visibility.Visible : Visibility.Collapsed;
        BackupOptions.Visibility = BackingUp ? Visibility.Visible : Visibility.Collapsed;
        var payload = _payload?.ToString(3);

        if (!InstallerCore.HasPayload)
        {
            Heading.Text = Loc.T("Setup package incomplete");
            SubHeading.Text = Loc.T("This setup was built without the launcher files. Run build.ps1 to create a full setup.");
            PrimaryButton.Visibility = Visibility.Collapsed;
            Options.Visibility = Visibility.Collapsed;
            return;
        }

        if (_installed == null)
        {
            Heading.Text = Loc.T("Install PyroLauncher");
            SubHeading.Text = Loc.F("Version {0} - a Minecraft launcher for modded instances.", payload);
            PrimaryButton.Content = Loc.T("Install");
            return;
        }

        // Already installed: locations are fixed; offer update / repair / downgrade.
        PathBox.IsEnabled = BrowseInstall.IsEnabled = false;
        var cmp = _payload!.CompareTo(_installed.Version);
        if (cmp > 0)
        {
            Heading.Text = Loc.T("Update available");
            SubHeading.Text = Loc.F("Update PyroLauncher from {0} to {1}. Your instances and settings are kept.", _installed.Version.ToString(3), payload);
            PrimaryButton.Content = Loc.T("Update");
        }
        else if (cmp == 0)
        {
            Heading.Text = Loc.T("PyroLauncher is installed");
            SubHeading.Text = Loc.F("Version {0} is already installed. You can repair it by reinstalling the files.", payload);
            PrimaryButton.Content = Loc.T("Repair");
        }
        else
        {
            Heading.Text = Loc.T("A newer version is installed");
            SubHeading.Text = Loc.F("Installed: {0}. This setup contains {1}.", _installed.Version.ToString(3), payload);
            PrimaryButton.Content = Loc.T("Downgrade");
        }
    }

    // ---- Connecting to existing data ----

    private void ConnectData_Click(object sender, RoutedEventArgs e)
    {
        DescribeExisting();
        SetupMain();
        MeasureBackup();
    }

    private void ExistingBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        DescribeExisting();
        MeasureBackup();
    }

    // ---- Backup ----

    private bool BackingUp => BackupData.IsChecked == true && BackupPanel.Visibility == Visibility.Visible;
    private string _backupDefault = "";
    private long? _backupBytes;
    private int _measureId;

    /// <summary>Where the settings and the instances to back up are now: the installed launcher's, or the kept data being connected to.</summary>
    private (string LauncherDir, string InstancesDir)? BackupSources()
    {
        if (_installed != null) return (InstallerCore.UserDataDir, Storage.InstancesDir);
        if (FullFolder(ExistingBox.Text) is not { } dir || !Storage.CanConnect(dir)) return null;
        return (InstallerCore.UserDataDir, Storage.Connect(dir).Instances);
    }

    private void BackupData_Click(object sender, RoutedEventArgs e)
    {
        if (BackupData.IsChecked == true && (BackupBox.Text.Trim().Length == 0 || BackupBox.Text == _backupDefault))
        {
            _backupDefault = Backup.DefaultRoot(_installed?.Path ?? PathBox.Text.Trim());
            BackupBox.Text = _backupDefault;
        }
        SetupMain();
        MeasureBackup();
    }

    private void BrowseBackup_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = Loc.T("Choose where to keep the backup") };
        try { if (Directory.Exists(BackupBox.Text)) dlg.InitialDirectory = BackupBox.Text; } catch { }
        if (dlg.ShowDialog(this) == true) BackupBox.Text = dlg.FolderName;
    }

    private void BackupBox_TextChanged(object sender, TextChangedEventArgs e) => ShowBackupWarning();

    /// <summary>Works out how much the backup takes, in the background, then shows the warning.</summary>
    private async void MeasureBackup()
    {
        var id = ++_measureId;
        _backupBytes = null;
        ShowBackupWarning();
        if (!BackingUp || BackupSources() is not { } src) return;
        var bytes = await Task.Run(() => Backup.Measure(Backup.Items(src.LauncherDir, src.InstancesDir)));
        if (id != _measureId) return;
        _backupBytes = bytes;
        ShowBackupWarning();
    }

    /// <summary>Shown only once the backup is ticked: what it copies, how much space it takes and that it stays until deleted by hand.</summary>
    private void ShowBackupWarning()
    {
        if (!BackingUp) { BackupWarning.Text = ""; return; }
        if (BackupSources() == null) { BackupWarning.Text = Loc.T("No PyroLauncher data found in that folder."); return; }
        if (_backupBytes is not { } bytes) { BackupWarning.Text = Loc.T("Measuring your data…"); return; }
        var root = FullFolder(BackupBox.Text);
        var drive = root != null ? Path.GetPathRoot(root) ?? root : "?";
        var text = Loc.F("All of your settings, accounts, instances and server packs will be copied: this takes about {0} more on {1}. Downloaded game files, Java and caches are not copied, they are downloaded again when needed.\nThe backup is never deleted automatically. Delete it yourself once you no longer need it.",
            Storage.FormatBytes(bytes), drive);
        if (root == null) text += "\n" + Loc.T("That backup folder isn't valid.");
        else if (BackupSources() is { } src && Backup.Validate(root, Backup.Items(src.LauncherDir, src.InstancesDir), bytes) is { } err) text += "\n" + err;
        BackupWarning.Text = text;
    }

    /// <summary>The backup to make, after checking the folder and the free space; null with nothing ticked. False: it can't be made.</summary>
    private async Task<(bool Ok, InstallerCore.BackupChoice? Choice)> PrepareBackup(string launcherDir, string instancesDir)
    {
        if (!BackingUp) return (true, null);
        if (FullFolder(BackupBox.Text) is not { } root) { Tell(Loc.T("That backup folder isn't valid.")); return (false, null); }
        var items = Backup.Items(launcherDir, instancesDir);
        var bytes = await Task.Run(() => Backup.Measure(items));
        if (Backup.Validate(root, items, bytes) is { } err) { Tell(err); return (false, null); }
        return (true, new InstallerCore.BackupChoice(Backup.NewFolder(root, _installed?.Version), items, launcherDir, instancesDir));
    }

    private void BrowseExisting_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = Loc.T("Choose the folder with your PyroLauncher data") };
        try { if (Directory.Exists(ExistingBox.Text)) dlg.InitialDirectory = ExistingBox.Text; } catch { }
        if (dlg.ShowDialog(this) == true) ExistingBox.Text = Storage.FindDataDir(dlg.FolderName);
    }

    /// <summary>The typed folder as a full path, or null when it isn't one.</summary>
    private static string? FullFolder(string text)
    {
        try
        {
            text = Environment.ExpandEnvironmentVariables(text.Trim());
            return Path.IsPathFullyQualified(text) ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(text)) : null;
        }
        catch { return null; }
    }

    /// <summary>Says what the launcher will find when connected to the chosen folder.</summary>
    private void DescribeExisting()
    {
        var none = Loc.T("No PyroLauncher data found in that folder.");
        if (FullFolder(ExistingBox.Text) is not { } dir || !Storage.CanConnect(dir))
        {
            ExistingHint.Text = none;
            return;
        }

        var (instances, gameData) = Storage.Connect(dir);
        var found = new List<string>();
        var count = Storage.CountFolders(Path.Combine(instances, "instances"));
        if (count > 0) found.Add(Loc.F("instances: {0}", count));
        count = Storage.CountFolders(Path.Combine(instances, "servers"));
        if (count > 0) found.Add(Loc.F("server packs: {0}", count));
        if (Storage.GameDataSubfolders.Any(s => Storage.NonEmptyDir(Path.Combine(gameData, s)))) found.Add(Loc.T("game files"));
        if (Storage.HasSettings()) found.Add(Loc.T("settings and accounts"));
        if (found.Count == 0)
        {
            ExistingHint.Text = none;
            return;
        }

        var text = Loc.F("Found {0}. Anything missing is created or downloaded again.", string.Join(", ", found));
        if (!Storage.SamePath(instances, gameData))
            text += "\n" + Loc.F("Instances: {0}\nGame files: {1}", instances, gameData);
        ExistingHint.Text = text;
    }

    // ---- Pages, progress and result ----

    /// <summary>Texts of the progress and result pages, kept as functions so they follow a language switch.</summary>
    private Func<string>? _progressTitle;
    private (Func<string> Title, Func<string> Text)? _result;
    private Stopwatch? _workClock;

    private void ShowPage(FrameworkElement page, bool animate = true)
    {
        foreach (var p in new FrameworkElement[] { MainPage, UninstallPage, ProgressPage, DonePage })
            if (p != page) p.Visibility = Visibility.Collapsed;
        page.Visibility = Visibility.Visible;
        if (!animate) return;

        var dur = TimeSpan.FromMilliseconds(380);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var shift = new TranslateTransform(24, 0);
        page.RenderTransform = shift;
        shift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(24, 0, dur) { EasingFunction = ease });
        page.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, dur) { EasingFunction = ease });
    }

    /// <summary>Locks the window and shows the progress ring.</summary>
    private void StartWork(Func<string> title)
    {
        _busy = true;
        CloseX.IsEnabled = false;
        _progressTitle = title;
        ProgressTitle.Text = title();
        ProgressStatus.Text = "";
        Orb.Reset();
        _workClock = Stopwatch.StartNew();
        ShowPage(ProgressPage);
    }

    /// <summary>Lets the ring visibly finish before the result replaces it.</summary>
    private async Task FinishWork(bool ok)
    {
        var minimum = TimeSpan.FromSeconds(1.6) - (_workClock?.Elapsed ?? TimeSpan.Zero);
        if (minimum > TimeSpan.Zero) await Task.Delay(minimum);
        if (ok) { Orb.Progress = 1; await Task.Delay(650); }
        _busy = false;
        CloseX.IsEnabled = true;
        _progressTitle = null;
    }

    private void ShowResult(bool ok, Func<string> title, Func<string> text, bool canLaunch)
    {
        _result = (title, text);
        DoneTitle.Text = title();
        DoneText.Text = text();
        DoneCheck.Visibility = ok ? Visibility.Visible : Visibility.Collapsed;
        DoneCross.Visibility = ok ? Visibility.Collapsed : Visibility.Visible;
        LaunchAfter.Visibility = canLaunch ? Visibility.Visible : Visibility.Collapsed;
        ShowPage(DonePage);

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        DoneRing.BeginAnimation(System.Windows.Shapes.Shape.StrokeDashOffsetProperty, new DoubleAnimation(93, 0, TimeSpan.FromMilliseconds(650)) { EasingFunction = ease });
        var mark = ok ? DoneCheck : DoneCross;
        mark.BeginAnimation(System.Windows.Shapes.Shape.StrokeDashOffsetProperty, new DoubleAnimation(ok ? 16 : 12, 0, TimeSpan.FromMilliseconds(420))
            { BeginTime = TimeSpan.FromMilliseconds(450), EasingFunction = ease });
    }

    private Progress<(string msg, double pct)> MakeProgress() => new(p =>
    {
        ProgressStatus.Text = p.msg;
        Orb.Progress = p.pct;
    });

    /// <summary>A message with only an OK button.</summary>
    private void Tell(string text) => PromptWindow.Show(this, Loc.T("PyroLauncher Setup"), text, false, null, Loc.T("OK"));

    /// <summary>A question with Cancel and one action. True: the action was chosen.</summary>
    private bool Confirm(string title, string text, string action, bool warning = true) =>
        PromptWindow.Show(this, title, text, warning, Loc.T("Cancel"), action) == 0;

    /// <summary>Warns that everything found in the chosen folders will be deleted. False: the user said no.</summary>
    private bool ConfirmFreshStart(IReadOnlyList<string> entries)
    {
        var (count, size, names) = Describe(entries);
        return Confirm(Loc.T("Delete these files?"),
            Loc.F("The folders you chose already have files in them: {0} ({1}). They will all be permanently deleted. This can't be undone.\n\nDid you uninstall PyroLauncher and keep your instances or settings? Choose Cancel and tick \"Connect to data from an earlier install\" to keep them.\n\n{2}",
                count, size, names),
            Loc.T("Delete and continue"));
    }

    /// <summary>When connecting to kept data: warns about other things in the program's folder.</summary>
    private bool ConfirmProgramFolder(string folder, IReadOnlyList<string> entries)
    {
        var (count, size, names) = Describe(entries);
        return Confirm(Loc.T("Delete these files?"),
            Loc.F("{0} also has files that aren't PyroLauncher settings or data: {1} ({2}).\n\n{3}\n\nThey will be permanently deleted. This can't be undone.",
                folder, count, size, names),
            Loc.T("Delete and continue"));
    }

    private static (string Count, string Size, string Names) Describe(IReadOnlyList<string> entries)
    {
        var (files, bytes) = Storage.Measure(entries);
        var names = string.Join("\n", entries.Take(8).Select(e => "• " + e));
        if (entries.Count > 8) names += "\n" + Loc.F("…and {0} more", entries.Count - 8);
        var count = Loc.Language == "ru"
            ? $"{files} {RuPlural(files, "файл", "файла", "файлов")}"
            : files == 1 ? "1 file" : $"{files} files";
        return (count, Storage.FormatBytes(bytes), names);
    }

    private static string RuPlural(long n, string one, string few, string many)
    {
        n = Math.Abs(n);
        if (n % 10 == 1 && n % 100 != 11) return one;
        if (n % 10 is >= 2 and <= 4 && (n % 100 < 10 || n % 100 >= 20)) return few;
        return many;
    }

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        var fresh = _installed == null;
        var dir = PathBox.Text.Trim();
        if (dir.Length == 0) return;
        try { dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir)); }
        catch { Tell(Loc.T("That launcher location isn't valid.")); return; }

        InstallerCore.DataChoice? data = null;
        if (fresh)
        {
            if (Storage.ValidateFolder(dir) is { } err) { Tell(err); return; }

            var launcherDir = InstallerCore.DefaultUserDataDir;
            if (LauncherBox.Text.Trim().Length > 0)
            {
                if (FullFolder(LauncherBox.Text) is not { } typed) { Tell(Loc.T("That settings folder isn't valid.")); return; }
                launcherDir = typed;
            }
            if (Storage.ValidateStorageFolder(launcherDir) is { } lerr) { Tell(lerr); return; }

            if (ConnectData.IsChecked == true)
            {
                if (FullFolder(ExistingBox.Text) is not { } existing) { Tell(Loc.T("That data folder isn't valid.")); return; }
                if (Storage.ValidateStorageFolder(existing) is { } xerr) { Tell(xerr); return; }
                if (!Storage.CanConnect(existing)) { Tell(Loc.T("No PyroLauncher data found in that folder.")); return; }
                var (instances, gameData) = Storage.Connect(existing);
                // Settings and data are kept; anything else in the program's folder makes way for it.
                var other = InstallerCore.ProgramEntries(dir, [.. Storage.DataFolders(), launcherDir, instances, gameData]);
                if (other.Count > 0 && !ConfirmProgramFolder(dir, other)) return;
                data = new InstallerCore.DataChoice(launcherDir, instances, gameData, [], Existing: true);
            }
            else
            {
                var dataDir = DataBox.Text.Trim();
                if (dataDir.Length == 0) dataDir = launcherDir;
                try { dataDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Environment.ExpandEnvironmentVariables(dataDir))); }
                catch { Tell(Loc.T("That data folder isn't valid.")); return; }
                if (Storage.ValidateStorageFolder(dataDir) is { } derr) { Tell(derr); return; }

                // A fresh start: whatever is in the chosen folders is deleted, after saying so.
                var delete = Storage.FoundEntries(dir, launcherDir, dataDir);
                if (delete.Count > 0 && !ConfirmFreshStart(delete)) return;
                data = new InstallerCore.DataChoice(launcherDir, dataDir, dataDir, delete);
            }
        }

        // Kept data being connected to, or the installed launcher's.
        var (backupOk, backup) = await PrepareBackup(InstallerCore.UserDataDir, data?.InstancesDir ?? Storage.InstancesDir);
        if (!backupOk) return;

        if (InstallerCore.IsLauncherRunning(dir) &&
            !Confirm(Loc.T("PyroLauncher is running"), Loc.T("It has to be closed to continue."), Loc.T("Close and continue"), false))
            return;

        StartWork(() => fresh ? Loc.T("Installing…") : Loc.T("Updating…"));
        string BackupNote() => backup == null ? "" : "\n\n" + Loc.F("A backup of your data is in {0}. It is not deleted automatically: delete it yourself once you no longer need it.", backup.Folder);
        Exception? error = null;
        try { await InstallerCore.InstallAsync(dir, DesktopShortcut.IsChecked == true, MakeProgress(), data, backup); }
        catch (Exception ex) { error = ex; }
        await FinishWork(error == null);

        if (error != null)
        {
            var backupKept = backup != null && Directory.Exists(backup.Folder);
            ShowResult(false, () => Loc.T("Setup failed"), () => error.Message + (backupKept ? BackupNote() : ""), canLaunch: false);
            return;
        }

        _launchDir = dir;
        ShowResult(true, () => Loc.T("All set"), () =>
        {
            var text = Loc.F("PyroLauncher {0} is installed in {1}.", _payload?.ToString(3), dir);
            if (data != null)
            {
                var custom = new[] { data.InstancesDir, data.GameDataDir }.Distinct(StringComparer.OrdinalIgnoreCase)
                    .Where(d => !Storage.SamePath(d, InstallerCore.UserDataDir)).ToList();
                if (custom.Count > 0)
                    text += "\n" + Loc.F("Instances and game files are stored in {0}.", string.Join(", ", custom));
                if (!Storage.SamePath(data.LauncherDir, InstallerCore.DefaultUserDataDir))
                    text += "\n" + Loc.F("Settings and accounts are stored in {0}.", data.LauncherDir);
            }
            return text + BackupNote();
        }, canLaunch: true);
    }

    // ---- Uninstall page ----

    private void BuildDataOptions()
    {
        foreach (var cat in InstallerCore.DataCategories)
        {
            var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            var box = new CheckBox { IsChecked = false };
            box.Click += (_, _) => SyncSelectAll();
            panel.Children.Add(box);
            var desc = new TextBlock
            {
                FontSize = 12,
                Margin = new Thickness(28, 3, 0, 0),
                TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)FindResource("Muted"),
            };
            panel.Children.Add(desc);
            CategoryList.Children.Add(panel);
            _dataBoxes.Add((cat, box, desc));
        }
        SyncSelectAll();
    }

    /// <summary>"Delete everything" is ticked when all are, dashed when some are, empty when none are.</summary>
    private void SyncSelectAll()
    {
        var n = _dataBoxes.Count(b => b.box.IsChecked == true);
        SelectAll.IsChecked = n == 0 ? false : n == _dataBoxes.Count ? true : null;
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        // Clicking cycles through the three states; treat "partial" as "tick everything".
        var all = _dataBoxes.Any(b => b.box.IsChecked != true);
        foreach (var (_, box, _) in _dataBoxes) box.IsChecked = all;
        SyncSelectAll();
    }

    private List<InstallerCore.DataCategory> SelectedData =>
        _dataBoxes.Where(b => b.box.IsChecked == true).Select(b => b.cat).ToList();

    private async void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        var selected = SelectedData;
        var folders = string.Join("\n", Storage.DataFolders());
        var plan = InstallerCore.PlanUninstall(InstallerCore.GetInstalled(), selected.Select(c => c.Key).ToList());
        if (!UninstallPreviewWindow.Show(this, plan)) return;

        StartWork(() => Loc.T("Uninstalling…"));
        Exception? error = null;
        try { await InstallerCore.UninstallAsync(plan, MakeProgress()); }
        catch (Exception ex) { error = ex; }
        await FinishWork(error == null);

        if (error != null)
        {
            ShowResult(false, () => Loc.T("Uninstall failed"), () => error.Message, canLaunch: false);
            return;
        }
        ShowResult(true, () => Loc.T("PyroLauncher was removed"), () =>
        {
            var kept = InstallerCore.DataCategories.Where(c => !selected.Contains(c)).Select(c => Loc.T(c.Title).ToLower(Loc.Culture)).ToList();
            return kept.Count == 0
                ? Loc.T("The launcher and all of its data were deleted.")
                : selected.Count == 0
                    ? Loc.F("Your data is still in {0}.", folders.Replace("\n", ", "))
                    : Loc.F("Kept: {0} (in {1}).", string.Join(", ", kept), folders.Replace("\n", ", "));
        }, canLaunch: false);
    }

    // ---- Buttons ----

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = Loc.T("Choose the launcher location"), InitialDirectory = Path.GetDirectoryName(PathBox.Text) };
        if (dlg.ShowDialog(this) != true) return;
        var picked = dlg.FolderName;
        var useAsIs = Path.GetFileName(picked).Equals(InstallerCore.AppName, StringComparison.OrdinalIgnoreCase)
                      || Storage.SamePath(picked, DataBox.Text) || Storage.SamePath(picked, LauncherBox.Text);
        PathBox.Text = useAsIs ? picked : Path.Combine(picked, InstallerCore.AppName);
    }

    private void BrowseData_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = Loc.T("Choose the data folder for instances and game files") };
        try { if (Directory.Exists(DataBox.Text)) dlg.InitialDirectory = DataBox.Text; } catch { }
        if (dlg.ShowDialog(this) != true) return;
        // A folder that already has other things in it gets a PyroLauncher subfolder; an empty or PyroLauncher folder is used as it is.
        var picked = dlg.FolderName;
        var useAsIs = !Storage.NonEmptyDir(picked) || Storage.HasPyroData(picked) || Path.GetFileName(picked).Contains(InstallerCore.AppName, StringComparison.OrdinalIgnoreCase)
                      || Storage.SamePath(picked, PathBox.Text) || Storage.SamePath(picked, LauncherBox.Text);
        DataBox.Text = useAsIs ? picked : Path.Combine(picked, InstallerCore.AppName);
    }

    /// <summary>The default data folder is the launcher folder, wherever that is.</summary>
    private void ResetData_Click(object sender, RoutedEventArgs e) => DataBox.Text = LauncherBox.Text;

    private void LauncherBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        // A data folder that was left at its default follows the launcher folder.
        if (_installed == null && DataBox != null && DataBox.Text == _launcherText) DataBox.Text = LauncherBox.Text;
        _launcherText = LauncherBox.Text;
    }

    private void BrowseLauncher_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = Loc.T("Choose the settings folder") };
        try { if (Directory.Exists(LauncherBox.Text)) dlg.InitialDirectory = LauncherBox.Text; } catch { }
        if (dlg.ShowDialog(this) != true) return;
        var picked = dlg.FolderName;
        var useAsIs = Storage.CanBeLauncherFolder(picked) || Path.GetFileName(picked).Contains(InstallerCore.AppName, StringComparison.OrdinalIgnoreCase)
                      || Storage.SamePath(picked, PathBox.Text) || Storage.SamePath(picked, DataBox.Text);
        LauncherBox.Text = useAsIs ? picked : Path.Combine(picked, InstallerCore.AppName);
    }

    private void ResetLauncher_Click(object sender, RoutedEventArgs e) => LauncherBox.Text = InstallerCore.DefaultUserDataDir;

    private void Launch_Click(object sender, RoutedEventArgs e)
    {
        if (_installed != null) StartLauncher(_installed.Path);
        Close();
    }

    private void Finish_Click(object sender, RoutedEventArgs e)
    {
        if (_launchDir != null && LaunchAfter.IsChecked == true) StartLauncher(_launchDir);
        Close();
    }

    private static void StartLauncher(string dir)
    {
        try { Process.Start(new ProcessStartInfo(Path.Combine(dir, InstallerCore.ExeName)) { UseShellExecute = true, WorkingDirectory = dir }); }
        catch { }
    }

    private void ShowUninstall_Click(object sender, RoutedEventArgs e) => ShowPage(UninstallPage);
    private void Back_Click(object sender, RoutedEventArgs e) => ShowPage(MainPage);
    private void Close_Click(object sender, RoutedEventArgs e) { if (!_busy) Close(); }

    private void Frame_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is not TextBox) DragMove();
    }
}
