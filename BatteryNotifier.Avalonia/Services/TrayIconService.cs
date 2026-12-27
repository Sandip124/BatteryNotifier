using BatteryNotifier.Core.Utils;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using BatteryNotifier.Avalonia.Models;
using BatteryNotifier.Avalonia.Views;
using BatteryNotifier.Core;
using BatteryNotifier.Core.Logger;
using BatteryNotifier.Core.Managers;
using BatteryNotifier.Core.Services;
using Serilog;
using Tmds.DBus.Protocol;
using Velopack;
using Velopack.Sources;

namespace BatteryNotifier.Avalonia.Services;

internal sealed class TrayIconService : IDisposable
{
    private static readonly ILogger Logger = BatteryNotifierAppLogger.ForContext<TrayIconService>();
    private TrayIcon? _trayIcon;
    private NativeMenu? _trayMenu;
    private StatusNotifierWatcherMonitor? _watcherMonitor;
    private bool _usingNativeMacStatusItem;

    private const int MenuResume = 1;
    private const int MenuUpdates = 2;
    private const int MenuAbout = 3;
    private const int MenuExit = 4;
    private const int MenuPauseBase = 10;

    private static readonly IReadOnlyList<PauseOption> PauseOptions = NotificationPauseOptions.All;

    private NotificationManager? _notificationManager;
    private NotificationDisplayService? _displayService;
    private bool _disposed;

    private NativeMenuItem? _pauseNotificationsMenuItem;
    private NativeMenu? _pauseSubmenu;
    private NativeMenuItem? _showWindowMenuItem;
    private NativeMenuItem? _aboutMenuItem;
    private NativeMenuItem? _updateMenuItem;
    private NativeMenuItem? _exitMenuItem;

    public void Initialize()
    {
        try
        {
            var trayMenu = new NativeMenu();

            // Linux: GNOME opens this menu on a single click and forwards only double clicks, so the menu
            // needs "Open".
            if (OperatingSystem.IsLinux())
            {
                _showWindowMenuItem = new NativeMenuItem { Header = "Open BatteryNotifier" };
                _showWindowMenuItem.Click += OnShowWindowMenuItem;
                trayMenu.Add(_showWindowMenuItem);
                trayMenu.Add(new NativeMenuItemSeparator());
            }

            _pauseSubmenu = new NativeMenu();
            foreach (var option in PauseOptions)
            {
                var d = option.Duration;
                var optItem = new NativeMenuItem { Header = option.Label };
                optItem.Click += (_, _) => NotificationService.Instance.PauseNotifications(d);
                _pauseSubmenu.Add(optItem);
            }

            _pauseNotificationsMenuItem = new NativeMenuItem();
            UpdatePauseMenuItem(NotificationService.Instance.IsPaused);

            _aboutMenuItem = new NativeMenuItem { Header = "About" };
            _aboutMenuItem.Click += OnOpenAbout;

            _updateMenuItem = new NativeMenuItem { Header = "Check for Updates..." };
            _updateMenuItem.Click += OnCheckForUpdates;

            _exitMenuItem = new NativeMenuItem { Header = "Exit" };
            _exitMenuItem.Click += OnExit;

            trayMenu.Add(_pauseNotificationsMenuItem);
            trayMenu.Add(new NativeMenuItemSeparator());
            trayMenu.Add(_updateMenuItem);
            trayMenu.Add(_aboutMenuItem);
            trayMenu.Add(new NativeMenuItemSeparator());
            trayMenu.Add(_exitMenuItem);

            // Avalonia: TrayIcon cannot tell left from right clicks on macOS, so use a native status item
            // there.
            _usingNativeMacStatusItem = OperatingSystem.IsMacOS() && TryInstallMacStatusItem();

            if (!_usingNativeMacStatusItem)
            {
                _trayMenu = trayMenu;

                // Linux: construct the icon only once a tray host exists. On GNOME the host loads after
                // login.
                if (OperatingSystem.IsLinux())
                {
                    InstallTrayDBusCrashGuard();
                    _watcherMonitor = new StatusNotifierWatcherMonitor();
                    _watcherMonitor.AvailabilityChanged += OnSniHostAvailabilityChanged;
                    _watcherMonitor.Start();
                }
                else
                {
                    CreateTrayIcon();
                }
            }

            NotificationService.Instance.PausedChanged += OnPausedStateChanged;

            try
            {
                NotificationService.Instance.NotificationReceived += OnNotificationReceived;
                _notificationManager = new NotificationManager();
                _displayService = new NotificationDisplayService();
                _displayService.SetNotificationManager(_notificationManager);

                BatteryMonitorService.Instance.PowerLineStatusChanged += OnPowerLineStatusChanged;
            }
            catch (Exception serviceEx)
            {
                Logger.Warning(serviceEx, "Some battery services could not be initialized on this platform");
            }

            try
            {
                UpdateService.Instance.UpdateAvailable += OnUpdateAvailable;
                if (AppSettings.Instance.AutoCheckForUpdates)
                    UpdateService.Instance.StartBackgroundChecks();
            }
            catch (Exception updateEx)
            {
                Logger.Warning(updateEx, "Update service could not be initialized");
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to initialize TrayIcon");
        }
    }

    // Avalonia: a tray host that rejects the icon raises an unhandled exception on the dispatcher, which
    // ends the app.
    private static void InstallTrayDBusCrashGuard()
    {
        global::Avalonia.Threading.Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            if (e.Exception is not DBusErrorReplyException) return;
            if (e.Exception.StackTrace?.Contains("DBusTrayIconImpl", StringComparison.Ordinal) != true) return;

            Logger.Warning(e.Exception,
                "Tray icon registration was rejected by the SNI host; continuing without a tray icon");
            e.Handled = true;
        };
    }

    private void CreateTrayIcon()
    {
        if (_trayMenu == null) return;

        _trayIcon = new TrayIcon { ToolTipText = "BatteryNotifier" };

        try
        {
            using var assetLoader = AssetLoader.Open(AssetUris.LogoIco);
            _trayIcon.Icon = new WindowIcon(assetLoader);
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Failed to load tray icon from assets");
        }

        _trayIcon.Menu = _trayMenu;

        if (!OperatingSystem.IsMacOS())
            _trayIcon.Clicked += OnTrayIconClicked;

        // Avalonia: a TrayIcon only reaches the platform once registered here. Without this, the icon
        // never appears.
        if (Application.Current is { } app)
            TrayIcon.SetIcons(app, new TrayIcons { _trayIcon });
    }

    private void DestroyTrayIcon()
    {
        if (_trayIcon == null) return;

        if (Application.Current is { } app)
            TrayIcon.SetIcons(app, null);

        _trayIcon.Clicked -= OnTrayIconClicked;
        _trayIcon.Menu = null;
        _trayIcon.Dispose();
        _trayIcon = null;
    }

    // Linux: never replace a live icon. The old one releases the D-Bus name that the new one just claimed.
    private void OnSniHostAvailabilityChanged(bool available)
    {
        if (!available) return;

        global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (_disposed || _trayIcon != null) return;

            Logger.Information("SNI host appeared — creating tray icon");
            CreateTrayIcon();
        });
    }

    private static void OnResumeNotifications(object? sender, EventArgs e)
        => NotificationService.Instance.ResumeNotifications();

    private static void OnShowWindowMenuItem(object? sender, EventArgs e) => ShowMainWindow();

    private void UpdatePauseMenuItem(bool paused)
    {
        if (_pauseNotificationsMenuItem == null) return;

        _pauseNotificationsMenuItem.Click -= OnResumeNotifications;
        if (paused)
        {
            _pauseNotificationsMenuItem.Header = "Resume Notifications";
            _pauseNotificationsMenuItem.Menu = null;
            _pauseNotificationsMenuItem.Click += OnResumeNotifications;
        }
        else
        {
            _pauseNotificationsMenuItem.Header = "Pause notification for";
            _pauseNotificationsMenuItem.Menu = _pauseSubmenu;
        }
    }

    private void OnPausedStateChanged(bool paused)
    {
        if (paused) _displayService?.DismissAll();
        global::Avalonia.Threading.Dispatcher.UIThread.Post(() => UpdatePauseMenuItem(paused));
    }

    private void OnNotificationReceived(object? sender, NotificationMessageEventArgs notification)
    {
        _displayService?.DeliverNotification(notification);
    }

    private void OnPowerLineStatusChanged(object? sender, EventArgs e)
    {
        _displayService?.DismissAll();
    }

    private static bool TryInstallMacStatusItem()
    {
        try
        {
            return MacStatusItem.Install(
                LoadIconBytes(),
                onLeftClick: () => OnTrayIconClicked(null, EventArgs.Empty),
                menuProvider: BuildMacMenu,
                onMenuItem: HandleMacMenuSelection);
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Native macOS status item install threw; using Avalonia tray instead");
            return false;
        }
    }

    private static byte[] LoadIconBytes()
    {
        try
        {
            using var stream = AssetLoader.Open(AssetUris.MenuBarIconMono);
            using var ms = new System.IO.MemoryStream();
            stream.CopyTo(ms);
            return ms.ToArray();
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Failed to load macOS menu-bar icon asset");
            return Array.Empty<byte>();
        }
    }

    private static IReadOnlyList<MacMenuItem> BuildMacMenu()
    {
        var pauseEntry = NotificationService.Instance.IsPaused
            ? MacMenuItem.Item("Resume Notifications", MenuResume)
            : MacMenuItem.Sub("Pause notification for",
                PauseOptions.Select((o, i) => MacMenuItem.Item(o.Label, MenuPauseBase + i)).ToList());

        return new List<MacMenuItem>
        {
            pauseEntry,
            MacMenuItem.Separator,
            MacMenuItem.Item("Check for Updates...", MenuUpdates),
            MacMenuItem.Item("About", MenuAbout),
            MacMenuItem.Separator,
            MacMenuItem.Item("Exit", MenuExit),
        };
    }

    private static void HandleMacMenuSelection(int tag)
    {
        switch (tag)
        {
            case MenuResume: NotificationService.Instance.ResumeNotifications(); break;
            case MenuUpdates: OnCheckForUpdates(null, EventArgs.Empty); break;
            case MenuAbout: OpenAbout(); break;
            case MenuExit: OnExit(null, EventArgs.Empty); break;
            default:
                var index = tag - MenuPauseBase;
                if (index >= 0 && index < PauseOptions.Count)
                    NotificationService.Instance.PauseNotifications(PauseOptions[index].Duration);
                break;
        }
    }

    private static void OnTrayIconClicked(object? sender, EventArgs e)
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
            return;

        var mainWindow = desktop.MainWindow as MainWindow;
        Logger.Debug("Tray icon clicked: onScreen={OnScreen} isVisible={IsVisible} state={State}",
            mainWindow?.IsOnScreen, mainWindow?.IsVisible, mainWindow?.WindowState);

        // Linux: the window can be open behind others, so a click always raises it and never hides it.
        if (mainWindow is { IsOnScreen: true } && !OperatingSystem.IsLinux())
            HideMainWindow();
        else
            ShowMainWindow();
    }

    private static void HideMainWindow()
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
            return;

        if (desktop.MainWindow is MainWindow mainWindow)
            mainWindow.HideToTray();
    }

    internal static void ShowMainWindow()
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
            return;

        var mainWindow = App.MainWindowOf(desktop);

        EfficiencyModeService.SetWindowVisible(true);

        // Linux: on X11, Show can raise Deactivated before it returns, so note the time first.
        mainWindow.NotifyShown();

        // Linux: Mutter ignores a change from Minimized to Normal on a mapped window, and minimizes windows
        // without telling Avalonia. Unmap and map it, unless a dialog is open that would vanish with it.
        var needsRemap = OperatingSystem.IsLinux()
            ? !mainWindow.IsActive && mainWindow.OwnedWindows.Count == 0
            : mainWindow.WindowState == WindowState.Minimized;

        if (needsRemap)
        {
            mainWindow.Hide();
            mainWindow.WindowState = WindowState.Normal;
        }

        mainWindow.Show();
        mainWindow.BringToFront();

        Logger.Debug("Show main window: isVisible={IsVisible} state={State} isActive={IsActive}",
            mainWindow.IsVisible, mainWindow.WindowState, mainWindow.IsActive);
    }

    private static AboutWindow? _openAboutWindow;

    private static void OnOpenAbout(object? sender, EventArgs e) => OpenAbout();

    internal static void OpenAbout()
    {
        if (_openAboutWindow is { } existing)
        {
            existing.Activate();
            return;
        }

        var aboutWindow = new AboutWindow();
        aboutWindow.Closed += (_, _) =>
        {
            _openAboutWindow = null;
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop
                && desktop.MainWindow is MainWindow mainWindow && mainWindow.IsVisible)
                mainWindow.ScheduleAutoHideCheck();
        };
        _openAboutWindow = aboutWindow;
        aboutWindow.ShowStandalone();
    }

    private static void OnUpdateAvailable(object? sender, UpdateAvailableEventArgs e)
    {
        var safeTag = PlatformHelper.SanitizeExternalText(e.Release.TagName);
        InlineNotificationManager.Instance.Show(
            $"Update available: BatteryNotifier {safeTag}. Click 'Check for Updates' to install.", durationMs: 8000);
    }

    private static async void OnCheckForUpdates(object? sender, EventArgs e)
    {
        try
        {
            var mgr = new UpdateManager(new GithubSource(Constants.SourceRepositoryUrl, null, false));

            if (!mgr.IsInstalled)
            {
                var result = await UpdateService.Instance.CheckForUpdateManualAsync().ConfigureAwait(true);
                if (result.Status == CheckStatus.UpdateAvailable && result.Release != null)
                    ProcessRunner.Open(result.Release.HtmlUrl);
                else if (result.Status == CheckStatus.UpToDate)
                    InlineNotificationManager.Instance.Show(
                        $"You're running the latest version ({Constants.ApplicationVersion}).",
                        InlineNotificationLevel.Success);
                else if (result.Status == CheckStatus.Failed)
                    InlineNotificationManager.Instance.Show(
                        "Could not reach GitHub. Check your internet connection.",
                        InlineNotificationLevel.Error);
                return;
            }

            var updateInfo = await mgr.CheckForUpdatesAsync().ConfigureAwait(true);
            if (updateInfo == null)
            {
                InlineNotificationManager.Instance.Show(
                    $"You're running the latest version ({Constants.ApplicationVersion}).",
                    InlineNotificationLevel.Success);
                return;
            }

            InlineNotificationManager.Instance.Show(
                $"Downloading BatteryNotifier {updateInfo.TargetFullRelease.Version}...",
                InlineNotificationLevel.Info, durationMs: 30000);

            await mgr.DownloadUpdatesAsync(updateInfo).ConfigureAwait(true);

            InlineNotificationManager.Instance.Show(
                $"BatteryNotifier {updateInfo.TargetFullRelease.Version} downloaded. Restarting...",
                InlineNotificationLevel.Success, durationMs: 5000);

            await Task.Delay(2000).ConfigureAwait(true);

            mgr.ApplyUpdatesAndRestart(updateInfo.TargetFullRelease);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Update check/download failed");
            InlineNotificationManager.Instance.Show(
                "Update check failed. Check your internet connection.",
                InlineNotificationLevel.Error);
        }
    }

    private static void OnExit(object? sender, EventArgs e)
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Shutdown();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;

        try
        {
            NotificationService.Instance.NotificationReceived -= OnNotificationReceived;
            BatteryMonitorService.Instance.PowerLineStatusChanged -= OnPowerLineStatusChanged;
            UpdateService.Instance.UpdateAvailable -= OnUpdateAvailable;
            UpdateService.Instance.Dispose();

            _notificationManager?.Dispose();
            _notificationManager = null;
            _displayService?.DismissAll();
            _displayService = null;

            NotificationService.Instance.PausedChanged -= OnPausedStateChanged;

            if (_pauseNotificationsMenuItem != null)
            {
                _pauseNotificationsMenuItem.Click -= OnResumeNotifications;
                _pauseNotificationsMenuItem = null;
            }

            if (_showWindowMenuItem != null)
            {
                _showWindowMenuItem.Click -= OnShowWindowMenuItem;
                _showWindowMenuItem = null;
            }

            if (_aboutMenuItem != null)
            {
                _aboutMenuItem.Click -= OnOpenAbout;
                _aboutMenuItem = null;
            }

            if (_updateMenuItem != null)
            {
                _updateMenuItem.Click -= OnCheckForUpdates;
                _updateMenuItem = null;
            }

            if (_exitMenuItem != null)
            {
                _exitMenuItem.Click -= OnExit;
                _exitMenuItem = null;
            }
            
            if (_watcherMonitor != null)
            {
                _watcherMonitor.AvailabilityChanged -= OnSniHostAvailabilityChanged;
                _watcherMonitor.Dispose();
                _watcherMonitor = null;
            }

            DestroyTrayIcon();
            _trayMenu = null;

            if (_usingNativeMacStatusItem)
            {
                MacStatusItem.Uninstall();
                _usingNativeMacStatusItem = false;
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Error disposing TrayIconService");
        }

        _disposed = true;
    }
}
