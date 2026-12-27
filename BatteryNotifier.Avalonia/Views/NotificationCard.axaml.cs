using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using BatteryNotifier.Avalonia.Models;
using BatteryNotifier.Avalonia.Services;
using BatteryNotifier.Avalonia.ViewModels;
using BatteryNotifier.Core.Services;
using Serilog;

namespace BatteryNotifier.Avalonia.Views;

public partial class NotificationCard : Window
{
    private const double HiddenScale = 0.9;
    private const int SlideOffsetPx = 12;

    private static readonly TimeSpan AnimOutDuration = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan ProgressTickInterval = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan ClickSettleDelay = TimeSpan.FromMilliseconds(450);
    private const double HoverHighlightOpacity = 0.05;

    private static readonly TransformOperations Visible = TransformOperations.Parse("scale(1,1) translate(0px,0px)");
    private TransformOperations _hidden = BuildHiddenTransform(0, -SlideOffsetPx);

    private DispatcherTimer? _progressTimer;
    private DateTime _showTime;
    private bool _isDismissing;

    public event Action? Silenced;
    public event Action<bool>? Dismissed;

    public NotificationCard()
    {
        InitializeComponent();
    }

    public void SetAnchor(NotificationPosition position)
    {
        var (originX, originY) = AnchorOrigin(position);

        _hidden = BuildHiddenTransform(SlideForOrigin(originX), SlideForOrigin(originY));
        CardBorder.RenderTransformOrigin = new RelativePoint(originX, originY, RelativeUnit.Relative);
        CardBorder.RenderTransform = _hidden;
    }

    private static (double X, double Y) AnchorOrigin(NotificationPosition position) => position switch
    {
        NotificationPosition.TopLeft => (0, 0),
        NotificationPosition.TopCenter => (0.5, 0),
        NotificationPosition.TopRight => (1, 0),
        NotificationPosition.BottomLeft => (0, 1),
        NotificationPosition.BottomCenter => (0.5, 1),
        NotificationPosition.BottomRight => (1, 1),
        _ => (0.5, 0),
    };

    private static int SlideForOrigin(double origin) => (int)((origin - 0.5) * 2 * SlideOffsetPx);

    private static TransformOperations BuildHiddenTransform(int offsetX, int offsetY) =>
        TransformOperations.Parse(string.Create(CultureInfo.InvariantCulture,
            $"scale({HiddenScale},{HiddenScale}) translate({offsetX}px,{offsetY}px)"));

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        SetAboveFlashOverlay();
        ApplyAccentWash();

        CardBorder.Opacity = 0;
        CardBorder.RenderTransform = _hidden;

        // Avalonia: a transition needs one rendered frame in the old state, which takes two render passes.
        Dispatcher.UIThread.Post(() =>
            Dispatcher.UIThread.Post(() =>
            {
                CardBorder.Opacity = 1;
                CardBorder.RenderTransform = Visible;
                StartCountdown();
            }, DispatcherPriority.Render),
            DispatcherPriority.Render);
    }

    private void StartCountdown()
    {
        _showTime = DateTime.UtcNow;
        var duration = Core.Constants.NotificationDurationMs;

        ProgressBar.Width = CardBorder.Bounds.Width;

        _progressTimer = new DispatcherTimer { Interval = ProgressTickInterval };
        _progressTimer.Tick += (_, _) =>
        {
            var elapsed = (DateTime.UtcNow - _showTime).TotalMilliseconds;
            var remaining = Math.Max(0, 1.0 - elapsed / duration);

            ProgressBar.Width = CardBorder.Bounds.Width * remaining;

            if (remaining <= 0)
            {
                _progressTimer?.Stop();
                _ = Dismiss(userInitiated: DataContext is NotificationCardViewModel { IsChoosingPause: true });
            }
        };
        _progressTimer.Start();
    }

    private async Task Dismiss(bool userInitiated)
    {
        if (_isDismissing) return;
        _isDismissing = true;

        _progressTimer?.Stop();
        Dismissed?.Invoke(userInitiated);

        CardBorder.Opacity = 0;
        CardBorder.RenderTransform = _hidden;

        await Task.Delay(AnimOutDuration).ConfigureAwait(true);

        Close();
    }

    private void ApplyAccentWash()
    {
        if (DataContext is not NotificationCardViewModel vm) return;

        AccentWash.Background = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0.5, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(vm.AccentColorValue, 0.0),
                new GradientStop(Color.FromArgb(0, vm.AccentColorValue.R,
                    vm.AccentColorValue.G, vm.AccentColorValue.B), 1.0),
            }
        };
    }

    private void DismissButton_Click(object? sender,
        global::Avalonia.Interactivity.RoutedEventArgs e) => _ = Dismiss(userInitiated: true);

    private void PauseButton_Click(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (DataContext is not NotificationCardViewModel vm) return;

        vm.IsChoosingPause = true;
        _showTime = DateTime.UtcNow;
        Silenced?.Invoke();
    }

    private void PauseOption_Click(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_isDismissing || sender is not Button { Tag: PauseOption option }) return;

        _ = Dismiss(userInitiated: true);
        NotificationService.Instance.PauseNotifications(option.Duration);
    }

    private void Card_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_isDismissing || DataContext is NotificationCardViewModel { IsChoosingPause: true }) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (_showTime != default && DateTime.UtcNow - _showTime < ClickSettleDelay) return;

        TrayIconService.ShowMainWindow();
        _ = Dismiss(userInitiated: true);
    }

    private void Card_PointerEntered(object? sender, PointerEventArgs e) =>
        HoverOverlay.Opacity = HoverHighlightOpacity;

    private void Card_PointerExited(object? sender, PointerEventArgs e) =>
        HoverOverlay.Opacity = 0;

    private void SetAboveFlashOverlay()
    {
        if (!OperatingSystem.IsMacOS()) return;
        try
        {
            var nsWindow = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (nsWindow == IntPtr.Zero) return;

            objc_msgSend_IntPtr(nsWindow, sel_registerName("setLevel:"),
                (IntPtr)ScreenFlashOverlay.NsWindowLevelAboveScreenSaver);
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Could not raise the card above the flash");
        }
    }

    [DllImport("/usr/lib/libobjc.dylib")]
    private static extern IntPtr sel_registerName(string selector);

    [DllImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend")]
    private static extern void objc_msgSend_IntPtr(IntPtr receiver, IntPtr selector, IntPtr arg);

    protected override void OnClosed(EventArgs e)
    {
        _progressTimer?.Stop();
        _progressTimer = null;
        base.OnClosed(e);
    }
}
