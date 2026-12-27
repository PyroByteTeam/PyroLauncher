using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using PyroLauncher.Accounts;
using PyroLauncher.Core;
using PyroLauncher.Instances;
using PyroLauncher.UI;

namespace PyroLauncher.Desktop;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        Controls.Entrance.Register();
        Controls.PopupScale.Register();
    }

    public override void OnFrameworkInitializationCompleted()
    {
        Ui.Platform = new AvaloniaPlatform();
        Controls.AnimatedBitmap.Install();
        Controls.IdleProgress.Install();
        Sfx.Install();
        DataIntegrity.Preflight();
        AppPaths.Ensure();
        if (OperatingSystem.IsWindows()) Task.Run(FileAssociation.EnsureRegistered);
        Log.Info($"PyroLauncher {Http.AppVersion} starting on {System.Runtime.InteropServices.RuntimeInformation.OSDescription}");

        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            Log.Error("Unhandled UI exception", e.Exception);
            Dialogs.Toast(L.F("Unexpected error: {0}", e.Exception.Message), true);
            e.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error("Unobserved task exception", e.Exception);
            e.SetObserved();
        };

        SettingsService.Load();
        Loc.Instance.SetLanguage(SettingsService.Current.Language);
        ThemeService.Init();
        DownloadManager.Init();
        AccountManager.Load();
        Lan.LanService.Init();
        DataIntegrity.RecoverConfigs();
        InstanceManager.LoadAll();
        Servers.ServerPackManager.LoadAll();
        InstanceManager.Changed += DataIntegrity.QueueSave;
        Servers.ServerPackManager.Changed += DataIntegrity.QueueSave;
        AccountManager.Accounts.CollectionChanged += (_, _) => DataIntegrity.QueueSave();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow();
            desktop.MainWindow = window;
            window.Closed += (_, _) =>
            {
                DataIntegrity.SaveSnapshot();
                Views.ConsoleWindow.CloseAll();
                Servers.ServerPackManager.StopAll();
                Lan.LanService.Shutdown();
                SystemNotifications.Remove();
            };
            window.Opened += (_, _) =>
            {
                UI.ViewModels.MainViewModel.Instance.StartupCheck?.Start();
                UI.ViewModels.MainViewModel.Instance.CheckForUpdatesOnStartup();
                // Started by opening a modpack file in Explorer.
                if (desktop.Args?.FirstOrDefault(IsModpackFile) is { } pack)
                {
                    var import = new UI.ViewModels.ImportLauncherViewModel();
                    Dialogs.Show(import);
                    import.SetFile(Path.GetFullPath(pack));
                }
                if (AppPaths.UnavailableRoot is { } missing)
                    Dialogs.Toast(L.F("{0} isn't available, so the default folder is used until it's back: {1}", L.T("Settings folder"), missing), true);
                foreach (var (role, dir) in StorageLocations.Unavailable)
                    Dialogs.Toast(L.F("{0} isn't available, so the default folder is used until it's back: {1}",
                        role == StorageRole.Instances ? L.T("Instances folder") : L.T("Game files and cache folder"), dir), true);
            };
        }
        base.OnFrameworkInitializationCompleted();
    }

    private static bool IsModpackFile(string arg) =>
        (arg.EndsWith(Content.ModpackExporter.PyroExtension, StringComparison.OrdinalIgnoreCase)
         || arg.EndsWith(".mrpack", StringComparison.OrdinalIgnoreCase)) && File.Exists(arg);
}
