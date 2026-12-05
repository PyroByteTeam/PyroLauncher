using Avalonia.Controls;

namespace PyroLauncher.Desktop.Views;

public partial class VersionRestoreView : UserControl
{
    public VersionRestoreView()
    {
        InitializeComponent();
        // Take the keyboard with us: whatever had focus behind the dialog is disabled now.
        AttachedToVisualTree += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() => Focus());
    }
}
