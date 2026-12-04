using System.IO;
using System.Runtime.InteropServices;
using PyroLauncher.UI;

namespace PyroLauncher.Core;

public enum GuideActionKind { OpenPath, OpenRecycleBin, OpenStorageSettings, OpenSettings, OpenProfile, OpenReleases, OpenLogs, CheckAgain }

/// <summary>A button on a fix guide. Glyph is a Segoe Fluent Icons character (shown with the Icon converter).</summary>
public record GuideAction(string Label, string Glyph, GuideActionKind Kind, string? Path = null);

/// <summary>What to try for one start-up check problem: what it means, the steps in order, and buttons for the steps that have one.</summary>
public record FixGuide(string Title, string Summary, IReadOnlyList<string> Steps, IReadOnlyList<GuideAction> Actions);

/// <summary>
/// Fix guides for start-up check problems, and the two ways to get further help when they don't work: a prompt for an AI
/// assistant of the user's choice, then a prefilled GitHub bug report. Paths in both are shortened to "~" so the user's
/// name isn't shared by accident.
/// </summary>
public static class CheckGuides
{
    private static GuideAction OpenFolder(string? path, string? label = null) =>
        new(label ?? L.T("Open folder"), "\uE8B7", GuideActionKind.OpenPath, ExistingFolder(path));

    private static GuideAction CheckAgain => new(L.T("Check again"), "\uE72C", GuideActionKind.CheckAgain);
    private static GuideAction StorageSettings => new(L.T("Storage settings"), "\uE713", GuideActionKind.OpenStorageSettings);

    /// <summary>The folder itself, or the nearest parent that exists (a missing folder can't be opened).</summary>
    private static string? ExistingFolder(string? path)
    {
        for (var p = path; !string.IsNullOrEmpty(p); p = Path.GetDirectoryName(p))
            if (Directory.Exists(p)) return p;
        return null;
    }

    public static FixGuide For(CheckProblem problem)
    {
        var recycle = OperatingSystem.IsWindows() ? new GuideAction(L.T("Open Recycle Bin"), "\uE74D", GuideActionKind.OpenRecycleBin) : null;
        GuideAction[] With(params GuideAction?[] actions) => actions.Where(a => a != null && (a.Kind != GuideActionKind.OpenPath || a.Path != null)).ToArray()!;

        return problem.Kind switch
        {
            ProblemKind.StorageUnavailable => new(L.T("A data folder can't be reached"),
                L.T("The launcher keeps your data in a folder it can't open right now, so it uses the default folder for this session. Nothing in the original folder was changed."),
                [
                    L.T("If the folder is on a USB drive, external disk or network share, connect it and wait until it shows up in File Explorer."),
                    L.T("Check that the drive still has the same letter. Windows can give a reconnected drive a different one; change it back in Disk Management."),
                    L.T("If you moved or renamed the folder yourself, move it back, or choose its new place in Settings → Storage with \"Use existing\"."),
                    L.T("Press \"Check again\" once the folder is back."),
                ], With(CheckAgain, StorageSettings)),

            ProblemKind.NotWritable => new(L.T("The launcher can't save in a folder"),
                L.T("The folder exists, but Windows refused to let the launcher create a file in it. Until that is fixed, new settings, instances or downloads may not be saved."),
                [
                    L.T("Make sure the disk isn't full."),
                    L.T("Open Windows Security → Virus & threat protection → Ransomware protection. If \"Controlled folder access\" is on, allow PyroLauncher through it."),
                    L.T("If another antivirus is installed, add the launcher's folder to its exclusions."),
                    L.T("Right-click the folder → Properties and make sure \"Read-only\" isn't set; on the Security tab your user needs \"Modify\"."),
                    L.T("If the folder is inside OneDrive, make sure OneDrive is running and the folder is set to \"Always keep on this device\"."),
                    L.T("Press \"Check again\"."),
                ], With(OpenFolder(problem.Path), CheckAgain)),

            ProblemKind.StorageMoved => new(L.T("A storage folder changed"),
                L.T("Last time this kind of data was kept in another folder, and that folder still exists. If you changed it on purpose, there is nothing to do."),
                [
                    L.T("Open the old folder and look whether your instances or downloads are still there."),
                    L.T("To use it again, open Settings → Storage, choose the old folder and pick \"Use existing\"."),
                    L.T("If you don't need it any more, you can delete it once you're sure nothing in it is missing from the new folder."),
                ], With(OpenFolder(problem.Path, L.T("Open old folder")), StorageSettings)),

            ProblemKind.SettingsRestored or ProblemKind.ItemRestored => new(L.T("A file was restored"),
                L.T("The launcher was closed while it was saving (a crash, power loss or forced shutdown), and the file was finished from the save in progress. Usually nothing is lost."),
                [
                    L.T("Look through your settings or the instance and check that everything is as you left it."),
                    L.T("If this keeps happening, check the disk for errors: right-click the drive → Properties → Tools → Check."),
                ], With(OpenFolder(Path.GetDirectoryName(problem.Path)), problem.Kind == ProblemKind.SettingsRestored
                    ? new GuideAction(L.T("Open settings"), "\uE713", GuideActionKind.OpenSettings) : null)),

            ProblemKind.SettingsUnreadable => new(L.T("A settings file couldn't be read"),
                L.T("The file is damaged, so the launcher started with default values for it. The damaged file was copied aside first, so it can still be recovered."),
                [
                    L.T("If you have a backup (File History, OneDrive version history or a copy of the launcher folder), close the launcher and copy the old file back over the damaged one."),
                    L.T("Without a backup, set the affected settings again; the copy marked \".broken\" can be deleted after that."),
                    L.T("If a storage folder setting was lost, choose your folders again in Settings → Storage with \"Use existing\"."),
                ], With(OpenFolder(Path.GetDirectoryName(problem.Path)), StorageSettings)),

            ProblemKind.AccountsUnreadable => new(L.T("Accounts couldn't be read"),
                L.T("Accounts are stored encrypted for this Windows user. They can't be read when the key file (accounts.key) is missing, or when the launcher folder was copied from another computer or user. A copy of the file was kept."),
                [
                    L.T("If you restored the launcher folder from a backup, make sure accounts.key was restored too, then press \"Check again\"."),
                    L.T("Otherwise sign in again on the Profile page. Your Minecraft account itself is fine; only the saved sign-in was lost."),
                ], With(CheckAgain, new GuideAction(L.T("Open profile"), "\uE77B", GuideActionKind.OpenProfile), OpenFolder(AppPaths.Root))),

            ProblemKind.AccountsFewer => new(L.T("Fewer accounts than last time"),
                L.T("Some saved sign-ins are gone. If you removed them yourself, there is nothing to do."),
                [
                    L.T("Sign in again on the Profile page to add them back."),
                    L.T("If you restore accounts.dat and accounts.key from a backup together, the saved sign-ins come back."),
                ], With(new GuideAction(L.T("Open profile"), "\uE77B", GuideActionKind.OpenProfile), OpenFolder(AppPaths.Root))),

            ProblemKind.ItemsMissing => new(L.T("Instances or server packs are missing"),
                L.T("They were there when the launcher last closed and their folders are gone now. The launcher never deletes instances by itself, so they were most likely moved, deleted outside the launcher or are on a drive that isn't connected."),
                [
                    L.T("Look in the Recycle Bin for folders with these names and restore them."),
                    L.T("If your instances were on another drive or folder, connect it, or choose it in Settings → Storage with \"Use existing\"."),
                    L.T("Search your disks in File Explorer for the instance name; the folder may have been moved."),
                    L.T("Check your antivirus quarantine: it sometimes removes mod files or whole folders."),
                    L.T("If you have a backup, copy the folders back into the instances folder."),
                    L.T("Press \"Check again\" after restoring them."),
                ], With(recycle, OpenFolder(problem.Path), StorageSettings, CheckAgain)),

            ProblemKind.ItemUnreadable => new(L.T("A folder couldn't be loaded"),
                L.T("The folder and its files (worlds, mods, configs) are still there, but the file that describes it is missing or damaged, so it isn't shown in the launcher."),
                [
                    L.T("If you have a backup of the folder's instance.json (or server.json), copy it back into the folder and press \"Check again\"."),
                    L.T("Otherwise create a new instance with the same Minecraft version and mod loader."),
                    L.T("Open the old folder and copy its \"minecraft\" folder (worlds, mods, configs) into the new instance's folder, replacing what's there."),
                    L.T("Once the new instance works, delete the old folder; until then it stays untouched."),
                ], With(OpenFolder(problem.Path), CheckAgain)),

            ProblemKind.PersonalFewer => new(L.T("Some of your files are missing"),
                L.T("Fewer saved skins, themes or sounds were found than last time. If you deleted them yourself, there is nothing to do."),
                [
                    L.T("Look in the Recycle Bin and restore them."),
                    L.T("If you have a backup of the launcher folder, copy the files back into this folder."),
                ], With(recycle, OpenFolder(problem.Path))),

            ProblemKind.VersionMismatch => new(L.T("The installed version doesn't match"),
                L.T("Windows lists a different version of the launcher than the one running. This happens when an update was interrupted. The launcher can still work, but Apps & Features and updates may get confused."),
                [
                    L.T("Download the latest setup from the releases page and run it. Your instances and settings are kept."),
                    L.T("If the setup can't replace the files, close every launcher and game window first, or restart the computer and try again."),
                ], With(new GuideAction(L.T("Open releases page"), "\uE896", GuideActionKind.OpenReleases))),

            _ => new(L.T("This part couldn't be checked"),
                L.T("The check itself failed, which doesn't mean anything is lost."),
                [
                    L.T("Press \"Check again\"."),
                    L.T("Restart the launcher, or the computer, and see whether it happens again."),
                    L.T("The log shows what went wrong."),
                ], With(CheckAgain, new GuideAction(L.T("Open logs"), "\uE9D9", GuideActionKind.OpenLogs))),
        };
    }

    // ---- Getting more help ----

    /// <summary>"Windows 11 (10.0.26100)": Windows 11 still reports version 10, so the build number tells them apart.</summary>
    public static string OsName()
    {
        if (OperatingSystem.IsWindows())
            return (Environment.OSVersion.Version.Build >= 22000 ? "Windows 11" : "Windows 10") + $" ({Environment.OSVersion.Version})";
        if (OperatingSystem.IsMacOS())
            return (RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "macOS (Apple Silicon)" : "macOS (Intel)") + $" {Environment.OSVersion.Version}";
        return RuntimeInformation.OSDescription;
    }

    /// <summary>Replaces the user's home folder and name with "~" and "&lt;user&gt;".</summary>
    public static string Anonymize(string text)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (home.Length > 3) text = text.Replace(home, "~", StringComparison.OrdinalIgnoreCase);
        var user = Environment.UserName;
        if (user.Length >= 3) text = text.Replace(user, "<user>", StringComparison.OrdinalIgnoreCase);
        return text;
    }

    private static string Steps(FixGuide guide) => string.Join("\n", guide.Steps.Select((s, i) => $"{i + 1}. {s}"));

    /// <summary>A question to paste into any AI assistant, in the UI language.</summary>
    public static string AiPrompt(string check, CheckProblem problem, FixGuide guide) => Anonymize(L.F(
        "I use PyroLauncher {0}, a Minecraft launcher, on {1}. When it started, its data check reported a problem.\n\n" +
        "Check: {2}\nProblem: {3}\nWhat it means: {4}\n\n" +
        "I already tried these suggested steps, but it didn't help:\n{5}\n\n" +
        "Please help me find out what else could cause this and how to fix it, step by step. Ask me for anything you need to know (\"~\" in paths is my user folder).",
        DataIntegrity.Current.ToString(3), OsName(), check, problem.Text, guide.Summary, Steps(guide)));

    /// <summary>The repository's bug report form, filled in. The user reviews and submits it on GitHub.</summary>
    public static string IssueUrl(string check, CheckProblem problem, FixGuide guide)
    {
        var os = OperatingSystem.IsWindows() ? (Environment.OSVersion.Version.Build >= 22000 ? "Windows 11" : "Windows 10")
            : OperatingSystem.IsMacOS() ? (RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "macOS (Apple Silicon)" : "macOS (Intel)")
            : OperatingSystem.IsLinux() ? "Linux" : "Other";
        // Issues are written in English so maintainers and other users can find them.
        var description = Anonymize(
            $"The start-up data check reported a problem.\n\n**Check:** {check}\n**Problem:** {problem.Text}\n**Kind:** {problem.Kind}\n\n" +
            "I went through the suggested fixes and asked an AI assistant, but it isn't solved.\n\n<!-- What else did you notice? -->");
        var steps = Anonymize("Suggested steps I tried:\n" + Steps(guide));
        var logs = "<!-- Please attach logs/launcher.log from the launcher folder (the \"Open logs\" button). -->";
        var title = Anonymize($"Start-up check: {check}: {Shorten(problem.Text, 80)}");
        return $"https://github.com/{Updater.Repo}/issues/new?template=bug_report.yml&labels=bug" +
               $"&title={Uri.EscapeDataString(title)}&version={Uri.EscapeDataString(DataIntegrity.Current.ToString(3))}" +
               $"&os={Uri.EscapeDataString(os)}&os-details={Uri.EscapeDataString(OsName())}" +
               $"&description={Uri.EscapeDataString(Shorten(description, 2500))}&steps={Uri.EscapeDataString(Shorten(steps, 2500))}" +
               $"&logs={Uri.EscapeDataString(logs)}";
    }

    private static string Shorten(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";
}
