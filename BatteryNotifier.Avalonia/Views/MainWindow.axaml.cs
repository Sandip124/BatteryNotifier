using System;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Transformation;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using BatteryNotifier.Avalonia.Services;
using BatteryNotifier.Avalonia.ViewModels;
using BatteryNotifier.Core.Logger;
using BatteryNotifier.Core.Services;
using BatteryNotifier.Core.Utils;
using Serilog;

namespace BatteryNotifier.Avalonia.Views;

public partial class MainWindow : Window
{
    private static readonly TransformOperations SettingsOffScreen = TransformOperations.Parse("translateX(400px)");
    private static readonly TransformOperations SettingsOnScreen = TransformOperations.Parse("translateX(0px)");
    private static readonly TimeSpan SettingsAnimDuration = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan SettingsOpacityDuration = TimeSpan.FromMilliseconds(150);

    private static Transitions MakeSettingsTransitions(Easing easing) => new()
    {
        new TransformOperationsTransition { Property = RenderTransformProperty, Duration = SettingsAnimDuration, Easing = easing },
        new DoubleTransition { Property = OpacityProperty, Duration = SettingsOpacityDuration, Easing = easing }
    };

    private static readonly ILogger Logger = BatteryNotifierAppLogger.ForContext<MainWindow>();

    private readonly Debouncer _positionSaveDebouncer = new();
    private const int TrayMargin = 8;
    private INotifyPropertyChanged? _subscribedViewModel;
    private MainWindowViewModel? _subscribedMainVm;
    private bool _isSettingsAnimating;

    private const int AutoHideGraceMs = 150;
    private const int TopmostBumpMs = 200;
    private static readonly TimeSpan ShowSettleTime = TimeSpan.FromMilliseconds(500);
    private DateTime _suppressAutoHideUntil;
    private bool _autoHidePending;
    private bool _activatedSinceShown;

    public MainWindow()
    {
        InitializeComponent();

        Deactivated += (_, _) => ScheduleAutoHideCheck();
        Activated += (_, _) => _activatedSinceShown = true;

        // Linux: window managers ignore the client area hint and draw a title bar, and X11 has no acrylic
        // blur.
        if (OperatingSystem.IsLinux())
        {
            WindowDecorations = WindowDecorations.None;
            TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        // Linux: the window hides by minimizing, and IsVisible stays true.
        if ((change.Property == IsVisibleProperty || change.Property == WindowStateProperty)
            && DataContext is MainWindowViewModel vm)
        {
            vm.OnWindowVisibilityChanged(IsOnScreen);
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_subscribedViewModel != null)
        {
            _subscribedViewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _subscribedViewModel = null;
        }
        if (_subscribedMainVm != null)
        {
            _subscribedMainVm.SettingsCloseRequested -= AnimateSettingsClose;
            _subscribedMainVm = null;
        }

        if (DataContext is INotifyPropertyChanged npc)
        {
            npc.PropertyChanged += OnViewModelPropertyChanged;
            _subscribedViewModel = npc;
        }

        if (DataContext is MainWindowViewModel vm)
        {
            vm.SettingsCloseRequested += AnimateSettingsClose;
            _subscribedMainVm = vm;
        }
    }

    public void PositionNearNotificationArea()
    {
        var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        if (screen == null) return;

        var scaling = screen.Scaling;
        var workArea = screen.WorkingArea;

        var winWidth = (int)(Width * scaling);
        var winHeight = (int)(Height * scaling);

        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            Position = new PixelPoint(
                workArea.Right - winWidth - TrayMargin,
                workArea.Y + TrayMargin);
        }
        else
        {
            Position = new PixelPoint(
                workArea.Right - winWidth - TrayMargin,
                workArea.Bottom - winHeight - TrayMargin);
        }
    }

    private void TitleBar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }

    private void Logo_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        e.Handled = true;
        TrayIconService.OpenAbout();
    }

    private void HealthBar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            vm.IsHealthSheetOpen = !vm.IsHealthSheetOpen;
        }
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);

        var settings = AppSettings.Instance;
        if (settings.WindowPositionX.HasValue && settings.WindowPositionY.HasValue)
        {
            var saved = new PixelPoint(settings.WindowPositionX.Value, settings.WindowPositionY.Value);

            var isOnScreen = Screens.All.Any(screen => screen.WorkingArea.Contains(saved));

            if (isOnScreen)
                Position = saved;
            else
                PositionNearNotificationArea();
        }
        else
        {
            PositionNearNotificationArea();
        }

        PositionChanged += OnPositionChanged;
    }

    private void OnPositionChanged(object? sender, PixelPointEventArgs e)
    {
        _positionSaveDebouncer.Debounce(() =>
        {
            var settings = AppSettings.Instance;
            settings.WindowPositionX = e.Point.X;
            settings.WindowPositionY = e.Point.Y;
            settings.Save();
        }, 500);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainWindowViewModel.CurrentView)) return;
        if (sender is not MainWindowViewModel vm) return;

        if (vm.CurrentView != null)
            AnimateSettingsOpen();
    }

    private void AnimateSettingsOpen()
    {
        if (_isSettingsAnimating) return;
        _isSettingsAnimating = true;

        SettingsContent.Transitions = MakeSettingsTransitions(new CubicEaseOut());
        SettingsContent.Opacity = 0;
        SettingsContent.RenderTransform = SettingsOffScreen;
        SettingsContent.IsVisible = true;

        DispatcherTimer.RunOnce(() =>
        {
            SettingsContent.Opacity = 1;
            SettingsContent.RenderTransform = SettingsOnScreen;
        }, TimeSpan.FromMilliseconds(16));

        DispatcherTimer.RunOnce(() => _isSettingsAnimating = false, SettingsAnimDuration);
    }

    private void AnimateSettingsClose()
    {
        if (_isSettingsAnimating) return;
        _isSettingsAnimating = true;

        SettingsContent.Transitions = MakeSettingsTransitions(new CubicEaseIn());
        SettingsContent.Opacity = 0;
        SettingsContent.RenderTransform = SettingsOffScreen;

        DispatcherTimer.RunOnce(() =>
        {
            SettingsContent.IsVisible = false;
            _isSettingsAnimating = false;
        }, SettingsAnimDuration);
    }

    // Linux: a minimized window still reports IsVisible, so use this to ask whether the user can see it.
    public bool IsOnScreen => IsVisible && WindowState != WindowState.Minimized;

    // Linux: Mutter refuses Activate after a click in the panel, so raise the window with Topmost.
    public void BringToFront()
    {
        Activate();

        if (!OperatingSystem.IsLinux()) return;

        Topmost = true;
        DispatcherTimer.RunOnce(() => Topmost = false, TimeSpan.FromMilliseconds(TopmostBumpMs));
    }

    public void ScheduleAutoHideCheck()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(ScheduleAutoHideCheck);
            return;
        }

        if (_autoHidePending) return;
        _autoHidePending = true;
        DispatcherTimer.RunOnce(EvaluateAutoHide, TimeSpan.FromMilliseconds(AutoHideGraceMs));
    }

    public void NotifyShown() => _suppressAutoHideUntil = DateTime.UtcNow + ShowSettleTime;

    private void EvaluateAutoHide()
    {
        _autoHidePending = false;

        if (!IsVisible || IsActive) return;
        if (DateTime.UtcNow < _suppressAutoHideUntil)
        {
            ScheduleAutoHideCheck();
            return;
        }
        if (OwnedWindows.Count > 0) return;

        // Linux: a window can be shown without focus and then get a stray Deactivated, so hide only after a
        // real activation.
        if (OperatingSystem.IsLinux() && !_activatedSinceShown) return;

        var appFocused = AppFocusTracker.IsApplicationFocused();
        if (appFocused == true) return;
        if (appFocused == null && AnyAppWindowActive()) return;

        Logger.Debug("Auto-hiding flyout: focus left the app (appFocused={AppFocused})", appFocused);
        HideToTray();
    }

    private static bool AnyAppWindowActive()
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
            return false;

        foreach (var w in desktop.Windows)
            if (w.IsActive) return true;
        return false;
    }

    public void HideToTray()
    {
        Logger.Debug("HideToTray: isVisible={IsVisible} state={State}", IsVisible, WindowState);
        _activatedSinceShown = false;

        // Linux: the tray can be missing, which would strand an unmapped window, so minimize to the dock.
        if (OperatingSystem.IsLinux())
        {
            WindowState = WindowState.Minimized;
        }
        else
        {
            Hide();
        }

        EfficiencyModeService.SetWindowVisible(false);
    }

    protected override void OnClosed(EventArgs e)
    {
        PositionChanged -= OnPositionChanged;
        _positionSaveDebouncer.Dispose();
        base.OnClosed(e);
    }
}
