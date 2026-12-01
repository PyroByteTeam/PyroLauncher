using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using PyroLauncher.Core;
using PyroLauncher.Desktop.Controls;
using PyroLauncher.UI;
using PyroLauncher.UI.ViewModels;

namespace PyroLauncher.Desktop;

public partial class MainWindow : Window
{
    public static MainWindow? Current { get; private set; }

    /// <summary>The state to go back to after being minimized or hidden (Normal or Maximized).</summary>
    public WindowState RestoreState { get; private set; } = WindowState.Normal;
    private IBackgroundPlayer? _video;

    public MainWindow()
    {
        InitializeComponent();
        Current = this;
        DataContext = new MainViewModel();
        // macOS draws its traffic-light buttons over the top-left corner: push the sidebar content down.
        if (OperatingSystem.IsMacOS()) Sidebar.Margin = new Thickness(0, 26, 0, 0);
        ThemeService.Apply(ThemeManager.Active);
        // Caption buttons sit top-right on Windows and Linux.
        HeaderRight.Margin = new Thickness(0, 0, OperatingSystem.IsMacOS() ? 12 : 150, 0);
        if (SettingsService.Current.StartFullscreen) WindowState = WindowState.Maximized;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        // Maximized with an extended client area, Windows places the frame edges off screen; keep the content inside the visible area.
        if (change.Property == OffScreenMarginProperty) Root.Margin = OffScreenMargin;
        if (change.Property == IsVisibleProperty || change.Property == WindowStateProperty)
        {
            PauseHiddenVideo();
            MemoryTrim.OnBackground(!IsVisible || WindowState == WindowState.Minimized);
        }
        if (change.Property != WindowStateProperty) return;
        var state = change.GetNewValue<WindowState>();
        // No borderless fullscreen (it hides the caption buttons and the taskbar), e.g. from the macOS green button.
        if (state == WindowState.FullScreen)
        {
            WindowState = WindowState.Maximized;
            return;
        }
        if (state != WindowState.Minimized) RestoreState = state;
    }

    /// <summary>F11 switches windowed fullscreen (maximized) on and off.</summary>
    public void ToggleFullscreen() =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.F11 && e.KeyModifiers == KeyModifiers.None)
        {
            ToggleFullscreen();
            e.Handled = true;
            return;
        }
        base.OnKeyDown(e);
    }

    /// <summary>Navigates first, then hides: hiding detaches the flyout content, which drops a bound command before it can run.</summary>
    private void OpenLanPage_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        (DataContext as MainViewModel)?.GoLanCommand.Execute(null);
        LanStatusButton.Flyout?.Hide();
    }

    /// <summary>Called by ThemeService: shows the theme's background image, video or animation, or lets the desktop show through
    /// (acrylic). <paramref name="video"/> is the file of a moving background.</summary>
    public void SetBackdrop(Bitmap? image, string? video, bool desktopShowsThrough, Color background)
    {
        SetVideo(video);
        if (video == null) BackdropImage.Source = image;
        BackdropImage.IsVisible = image != null || video != null;
        if (desktopShowsThrough)
        {
            TransparencyLevelHint = [WindowTransparencyLevel.AcrylicBlur, WindowTransparencyLevel.Blur, WindowTransparencyLevel.Transparent];
            Background = Brushes.Transparent;
        }
        else
        {
            TransparencyLevelHint = [WindowTransparencyLevel.None];
            Background = new SolidColorBrush(background);
        }
    }

    /// <summary>Starts, replaces or stops the moving background. Without FFmpeg a video doesn't play until it is downloaded.</summary>
    private void SetVideo(string? path)
    {
        if (_video?.Path == path) return;
        if (_video != null)
        {
            BackdropImage.Source = null;
            _video.Dispose();
            _video = null;
        }
        if (path == null) return;
        var ffmpeg = ThemeManager.IsVideo(path) ? FFmpeg.Find() : null;
        if (ThemeManager.IsVideo(path) && ffmpeg == null) return;
        BackdropImage.Source = null;
        try
        {
            void Show(Bitmap frame)
            {
                BackdropImage.Source = frame;
                BackdropImage.InvalidateVisual();
            }
            _video = ffmpeg != null ? new VideoPlayer(ffmpeg, path, Show) : new AnimationPlayer(path, Show);
            PauseHiddenVideo();
        }
        catch (Exception ex)
        {
            Log.Error($"Starting the background video {path} failed", ex);
            Dialogs.Toast(L.T("Couldn't play the background video."), true);
        }
    }

    /// <summary>No decoding while nobody can see it, e.g. minimized while the game runs.</summary>
    private void PauseHiddenVideo()
    {
        if (_video != null) _video.Paused = !IsVisible || WindowState == WindowState.Minimized;
    }

    protected override void OnClosed(EventArgs e)
    {
        SetVideo(null);
        base.OnClosed(e);
    }

    private void TitleBar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && e.ClickCount == 1) BeginMoveDrag(e);
    }

    private void TitleBar_DoubleTapped(object? sender, TappedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }
}
