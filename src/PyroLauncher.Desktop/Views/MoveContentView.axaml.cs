using Avalonia.Controls;
using Avalonia.Threading;

namespace PyroLauncher.Desktop.Views;

public partial class MoveContentView : UserControl
{
    public MoveContentView()
    {
        InitializeComponent();
        // Take the keyboard with us: whatever had focus behind the dialog is disabled now.
        AttachedToVisualTree += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() => Focus());
    }
}
