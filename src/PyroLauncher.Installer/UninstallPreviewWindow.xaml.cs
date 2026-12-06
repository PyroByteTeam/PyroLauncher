using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace PyroLauncher.Installer;

/// <summary>Shows every folder and file an uninstall is about to delete, as a tree, and asks to go ahead.</summary>
public partial class UninstallPreviewWindow : Window
{
    private const string Folder = "", File_ = "";
    /// <summary>Very large folders are cut off: the list is for checking, and thousands of rows add nothing.</summary>
    private const int MaxChildren = 500;

    private bool _accepted;

    public UninstallPreviewWindow(InstallerCore.UninstallPlan plan)
    {
        InitializeComponent();
        Title = TitleText.Text = Loc.T("What will be deleted");
        CancelButton.Content = Loc.T("Cancel");
        DeleteButton.Content = Loc.T("Delete and uninstall");
        SummaryText.Text = Loc.T("Measuring…");
        if (plan.ForgottenData.Count > 0)
        {
            NoteText.Text = Loc.F("The record of where your kept data is goes with the settings. To use it again, tick \"Connect to data from an earlier install\" and choose:\n{0}",
                string.Join("\n", plan.ForgottenData));
            NoteText.Visibility = Visibility.Visible;
        }
        BuildTree(plan);
        // Starts on Cancel, so an Enter pressed out of habit deletes nothing.
        Loaded += async (_, _) =>
        {
            CancelButton.Focus();
            var (files, bytes) = await Task.Run(() => Storage.Measure(plan.Entries));
            SummaryText.Text = Loc.F("{0} files ({1}) will be permanently deleted. This can't be undone. Open a folder to see what is in it; everything not listed here is kept.",
                files, Storage.FormatBytes(bytes));
        };
    }

    /// <summary>One branch per folder that something is deleted from.</summary>
    private void BuildTree(InstallerCore.UninstallPlan plan)
    {
        var emptied = plan.EmptiedFolders.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var groups = plan.Entries.GroupBy(e => Path.GetDirectoryName(e)!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        // A folder that only goes because it ends up empty still gets its branch.
        foreach (var dir in emptied)
            if (!groups.ContainsKey(dir)) groups[dir] = [];

        foreach (var (dir, entries) in groups.OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            var text = emptied.Contains(dir) ? Loc.F("{0}  (the folder itself is removed too)", dir) : dir;
            var root = Node(Folder, text);
            root.IsExpanded = true;
            root.FontWeight = FontWeights.SemiBold;
            foreach (var entry in Sorted(entries)) root.Items.Add(Entry(entry));
            Tree.Items.Add(root);
        }
    }

    private static IEnumerable<string> Sorted(IEnumerable<string> paths) =>
        paths.OrderByDescending(Directory.Exists).ThenBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase);

    /// <summary>A file or folder. A folder is read only when it's opened: instances hold many thousands of files.</summary>
    private static TreeViewItem Entry(string path)
    {
        if (!Directory.Exists(path)) return Node(File_, Path.GetFileName(path));
        var item = Node(Folder, Path.GetFileName(path));
        try
        {
            if (!Directory.EnumerateFileSystemEntries(path).Any()) return item;
        }
        catch { return item; }
        var placeholder = new TreeViewItem();
        item.Items.Add(placeholder);
        item.Expanded += (_, e) =>
        {
            if (e.OriginalSource != item || item.Items.Count != 1 || item.Items[0] != placeholder) return;
            item.Items.Clear();
            try
            {
                // A link to another folder is removed as a link; what it points to stays, so it isn't listed.
                if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) return;
                var children = Sorted(Directory.EnumerateFileSystemEntries(path)).ToList();
                foreach (var child in children.Take(MaxChildren)) item.Items.Add(Entry(child));
                if (children.Count > MaxChildren) item.Items.Add(Node("", Loc.F("…and {0} more", children.Count - MaxChildren)));
            }
            catch (Exception ex) { item.Items.Add(Node("", ex.Message)); }
        };
        return item;
    }

    private static TreeViewItem Node(string glyph, string text)
    {
        var header = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = new TextBlock { Text = glyph, Width = 22, VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        icon.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        header.Children.Add(icon);
        header.Children.Add(new TextBlock { Text = text });
        var item = new TreeViewItem { Header = header, Padding = new Thickness(2) };
        item.SetResourceReference(ForegroundProperty, "Fg");
        item.FontWeight = FontWeights.Normal;
        return item;
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        _accepted = true;
        Close();
    }

    private void Drag(object sender, MouseButtonEventArgs e) => DragMove();

    /// <summary>True: the user saw the list and chose to delete.</summary>
    public static bool Show(Window owner, InstallerCore.UninstallPlan plan)
    {
        var window = new UninstallPreviewWindow(plan) { Owner = owner };
        var content = (UIElement)owner.Content;
        content.Opacity = 0.4;
        try { window.ShowDialog(); }
        finally { content.Opacity = 1; }
        return window._accepted;
    }
}
