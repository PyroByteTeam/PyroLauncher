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
        Keybinds.ToggleFullscreen = ToggleFullscreen;
        // macOS draws its traffic-light buttons over the top-left corner: push the sidebar content down.
        if (OperatingSystem.IsMacOS()) Sidebar.Margin = new Thickness(0, 26, 0, 0);
        ThemeService.Apply(ThemeManager.Active);
        ApplyCompactMode();
        _railTimer.Tick += (_, _) => ApplyRailOpen();
        Rail.PointerEntered += (_, _) => RailHover(true);
        Rail.PointerExited += (_, _) => RailHover(false);
        ApplySidebarMode();
        SettingsService.AppearanceChanged += () => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            ApplyCompactMode();
            ApplySidebarMode();
        });
        if (SettingsService.Current.StartFullscreen) WindowState = WindowState.Maximized;
    }

    /// <summary>Content scale in compact mode.</summary>
    private const double CompactScale = 0.85;
    /// <summary>Compact mode lets the window shrink to this share of the normal minimum size.</summary>
    private const double CompactMinSize = 0.75;
    private const double BaseMinWidth = 980, BaseMinHeight = 640;
    private double _scale = 1;

    /// <summary>Compact mode draws the content smaller and lets the window shrink further.</summary>
    private void ApplyCompactMode()
    {
        var scale = SettingsService.Current.CompactMode ? CompactScale : 1;
        if (Math.Abs(scale - _scale) < 0.001 && ScaleHost.LayoutTransform != null) return;
        _scale = scale;
        ScaleHost.LayoutTransform = new ScaleTransform(scale, scale);
        var minSize = SettingsService.Current.CompactMode ? CompactMinSize : 1;
        MinWidth = Math.Round(BaseMinWidth * minSize);
        MinHeight = Math.Round(BaseMinHeight * minSize);
        ExtendClientAreaTitleBarHeightHint = Math.Round(44 * scale);
        // Caption buttons sit top-right on Windows and Linux and are drawn unscaled, so the header keeps clear of them.
        HeaderRight.Margin = new Thickness(0, 0, Math.Round((OperatingSystem.IsMacOS() ? 12 : 150) / scale), 0);
    }

    /// <summary>How long the pointer has to stay on the collapsed sidebar before it opens out, and off it before it closes.
    /// Brief enter/leave blips (tooltips, pointer capture, slow frames while the width animates) then don't make it pulse.</summary>
    private static readonly TimeSpan RailOpenDelay = TimeSpan.FromMilliseconds(90), RailCloseDelay = TimeSpan.FromMilliseconds(180);
    private readonly Avalonia.Threading.DispatcherTimer _railTimer = new();
    private bool _railHovered;

    private void RailHover(bool hovered)
    {
        _railHovered = hovered;
        _railTimer.Stop();
        if (hovered == Rail.Classes.Contains("open")) return;
        _railTimer.Interval = hovered ? RailOpenDelay : RailCloseDelay;
        _railTimer.Start();
    }

    private void ApplyRailOpen()
    {
        _railTimer.Stop();
        var open = _railHovered && !SettingsService.Current.SidebarAlwaysCollapsed;
        Rail.Classes.Set("open", open);
        RailShade.Classes.Set("open", open);
    }

    /// <summary>Settings → Layout: the sidebar can stay as icons only.</summary>
    private void ApplySidebarMode()
    {
        Rail.Classes.Set("pinned", SettingsService.Current.SidebarAlwaysCollapsed);
        ApplyRailOpen();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        // Maximized with an extended client area, Windows places the frame edges off screen; keep the content inside the visible area.
        if (change.Property == OffScreenMarginProperty) ScaleHost.Margin = OffScreenMargin;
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

    /// <summary>Switches windowed fullscreen (maximized) on and off.</summary>
    public void ToggleFullscreen() =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    /// <summary>Launcher shortcuts (Settings → Keybinds). Keys a focused control already used never get here.</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (KeyText.From(e) is { } gesture && Keybinds.Find(Keybinds.Normalize(gesture)) is { } action)
        {
            if (action.Id == Keybinds.Fullscreen)
            {
                ToggleFullscreen();
                e.Handled = true;
                return;
            }
            if (Keybinds.Run(action.Id))
            {
                e.Handled = true;
                return;
            }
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
