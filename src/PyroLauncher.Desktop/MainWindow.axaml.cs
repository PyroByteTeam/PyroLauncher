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

    /// <summary>The state to go back to after being minimized or hidden (Normal, Maximized or FullScreen).</summary>
    public WindowState RestoreState { get; private set; } = WindowState.Normal;
    private IBackgroundPlayer? _video;
    /// <summary>The state to go back to when leaving fullscreen.</summary>
    private WindowState _beforeFullscreen = WindowState.Normal;

    public MainWindow()
    {
        InitializeComponent();
        Current = this;
        DataContext = new MainViewModel();
        // macOS draws its traffic-light buttons over the top-left corner: push the sidebar content down.
        if (OperatingSystem.IsMacOS()) Sidebar.Margin = new Thickness(0, 26, 0, 0);
        ThemeService.Apply(ThemeManager.Active);
        if (SettingsService.Current.StartFullscreen) WindowState = WindowState.FullScreen;
        UpdateHeader();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty || change.Property == WindowStateProperty) PauseHiddenVideo();
        if (change.Property != WindowStateProperty) return;
        var state = change.GetNewValue<WindowState>();
        var old = change.GetOldValue<WindowState>();
        if (state == WindowState.FullScreen && old is WindowState.Normal or WindowState.Maximized) _beforeFullscreen = old;
        if (state != WindowState.Minimized) RestoreState = state;
        UpdateHeader();
    }

    /// <summary>Caption buttons sit top-right on Windows and Linux; in fullscreen there are none, so the exit button takes their place.</summary>
    private void UpdateHeader()
    {
        var fullscreen = WindowState == WindowState.FullScreen;
        ExitFullscreenButton.IsVisible = fullscreen;
        HeaderRight.Margin = new Thickness(0, 0, fullscreen || OperatingSystem.IsMacOS() ? 12 : 150, 0);
    }

    public void ToggleFullscreen() =>
        WindowState = WindowState == WindowState.FullScreen ? _beforeFullscreen : WindowState.FullScreen;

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

    private void ExitFullscreen_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (WindowState == WindowState.FullScreen) ToggleFullscreen();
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
        if (WindowState == WindowState.FullScreen) return;
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && e.ClickCount == 1) BeginMoveDrag(e);
    }

    private void TitleBar_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (WindowState == WindowState.FullScreen) return;
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }
}
