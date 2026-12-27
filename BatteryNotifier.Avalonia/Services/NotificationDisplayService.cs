using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using BatteryNotifier.Avalonia.ViewModels;
using BatteryNotifier.Avalonia.Views;
using BatteryNotifier.Core;
using BatteryNotifier.Core.Logger;
using BatteryNotifier.Core.Managers;
using BatteryNotifier.Core.Models;
using BatteryNotifier.Core.Services;
using BatteryNotifier.Core.Store;
using Serilog;

namespace BatteryNotifier.Avalonia.Services;

public sealed class NotificationDisplayService
{
    private static readonly ILogger Logger = BatteryNotifierAppLogger.ForContext("NotificationDisplayService");
    private NotificationCard? _card;
    private CancellationTokenSource? _playback;

    internal event Action<NotificationCard>? CardShown;

    private readonly List<ScreenFlashOverlay> _flashOverlays = new();
    private string? _flashScreenSignature;
    private IDisposable? _flashPoolTeardown;
    private static readonly TimeSpan FlashPoolIdle = TimeSpan.FromSeconds(60);
    private const int CardMargin = 20;

    private NotificationManager? _notificationManager;
    private Screens? _screens;

    public static NotificationDisplayService? Current { get; private set; }

    public void SetNotificationManager(NotificationManager manager)
    {
        _notificationManager = manager;
        Current = this;

        if (AppSettings.Instance.ScreenFlashEnabled)
            foreach (var alert in AppSettings.Instance.Alerts)
                FlashSequenceLibrary.Instance.EnsureGenerated(alert.Sound);

        if (_screens == null &&
            Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop &&
            desktop.MainWindow != null)
        {
            _screens = desktop.MainWindow.Screens;
            _screens.Changed += OnScreensChanged;
        }
    }

    private void OnScreensChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => OnScreensChanged(sender, e));
            return;
        }

        Logger.Information("Display configuration changed — refreshing notification/flash geometry");

        PositionCard();
        if (_screens != null)
            RefreshFlashPoolGeometry(_screens);
    }

    public void DeliverNotification(NotificationMessageEventArgs notification)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => DeliverNotification(notification));
            return;
        }

        var suppression = SystemStateDetector.GetSuppressionState();
        var isCritical = notification.Priority >= NotificationPriority.Critical;

        Logger.Information("Notification received: tag={Tag} DND={DND} fullscreen={Fullscreen} critical={Critical}",
            notification.Tag, suppression.IsDoNotDisturb, suppression.IsFullscreen, isCritical);

        if (suppression.ShouldSuppressToast && !isCritical)
        {
            Logger.Information("Notification suppressed (DND={DND}, fullscreen={Fullscreen})",
                suppression.IsDoNotDisturb, suppression.IsFullscreen);
            return;
        }

        var alert = !string.IsNullOrEmpty(notification.Tag)
            ? AppSettings.Instance.Alerts.Find(a => a.Id == notification.Tag)
            : null;

        var willPlaySound = !suppression.ShouldSuppressSound || isCritical;
        if (!willPlaySound)
            Logger.Information("Sound suppressed by DND");

        ShowNotification(notification, alert, playSound: willPlaySound, dismissalTag: notification.Tag);
    }

    public void ShowNotification(NotificationMessageEventArgs notification, BatteryAlert? alert,
        bool playSound = false, string? dismissalTag = null, Action? onClosed = null)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => ShowNotification(notification, alert, playSound, dismissalTag, onClosed));
            return;
        }

        var level = (int)BatteryManagerStore.Instance.BatteryLifePercent;
        var color = DetermineColor(alert, level);
        var title = alert?.Label ?? Constants.AppName;

        CloseCard();
        if (playSound && _notificationManager != null)
        {
            _playback = new CancellationTokenSource();
            _ = PlaySoundWithSyncedFlashAsync(notification, alert, color, _playback.Token);
        }
        else
        {
            TriggerFlash(color, FlashSequenceLibrary.Instance.Get(alert?.Sound));
            FlashSequenceLibrary.Instance.EnsureGenerated(alert?.Sound);
        }

        ShowCard(title, notification.Message, level, color, dismissalTag, onClosed);
    }

    private static readonly TimeSpan FlashSequenceReadyTimeout = TimeSpan.FromSeconds(3);

    private async Task PlaySoundWithSyncedFlashAsync(NotificationMessageEventArgs notification, BatteryAlert? alert, Color color,
        CancellationToken cancellation)
    {
        FlashSequence? sequence = null;
        if (AppSettings.Instance.ScreenFlashEnabled)
        {
            try
            {
                sequence = await FlashSequenceLibrary.Instance.GetOrGenerateAsync(alert?.Sound)
                    .WaitAsync(FlashSequenceReadyTimeout, cancellation).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (TimeoutException ex)
            {
                Logger.Debug(ex, "Flash envelope generation for {Sound} took longer than {Timeout} — " +
                    "using the default pulse for this play", alert?.Sound, FlashSequenceReadyTimeout);
            }
        }

        await _notificationManager!.PlayAlertSoundAsync(notification,
            onSoundStarted: () => Dispatcher.UIThread.Post(() =>
            {
                if (!cancellation.IsCancellationRequested) TriggerFlash(color, sequence);
            }), cancellation).ConfigureAwait(false);
    }

    private void TriggerFlash(Color color, FlashSequence? sequence)
    {
        if (!AppSettings.Instance.ScreenFlashEnabled) return;
        ShowScreenFlash(color, sequence);
    }

    private static Color DetermineColor(BatteryAlert? alert, int level)
    {
        if (alert?.FlashColor is { } hex && !string.IsNullOrEmpty(hex))
        {
            return Color.Parse(hex);
        }

        return alert?.Tone switch
        {
            AlertTone.Full => AlertAccent.Green,
            AlertTone.Low => level <= 10 ? AlertAccent.Red : AlertAccent.Amber,
            _ => LevelColor(level),
        };
    }

    private static Color LevelColor(int level)
    {
        if (level <= 10) return AlertAccent.Red;
        if (level <= 30) return AlertAccent.Amber;
        return AlertAccent.Green;
    }

    private void ShowScreenFlash(Color color, FlashSequence? sequence,
        int durationMs = Constants.NotificationDurationMs)
    {
        try
        {
            if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
                return;

            var screens = desktop.MainWindow?.Screens;
            if (screens == null) return;

            _flashPoolTeardown?.Dispose();
            _flashPoolTeardown = null;

            EnsureFlashPool(screens);
            foreach (var overlay in _flashOverlays)
            {
                overlay.Show();
                overlay.Flash(color, durationMs, sequence);
            }
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Failed to show screen flash overlay");
        }
    }

    private void EnsureFlashPool(Screens screens)
    {
        var all = screens.All;
        var signature = BuildScreenSignature(all);

        if (signature == _flashScreenSignature && _flashOverlays.Count == all.Count)
            return;

        foreach (var stale in _flashOverlays)
            stale.Close();
        _flashOverlays.Clear();

        foreach (var screen in all)
        {
            var overlay = new ScreenFlashOverlay();
            ApplyScreenGeometry(overlay, screen);
            _flashOverlays.Add(overlay);
            Logger.Information("Flash overlay created: {Width}x{Height} pos {Pos}",
                overlay.Width, overlay.Height, overlay.Position);
        }

        _flashScreenSignature = signature;
    }

    private void RefreshFlashPoolGeometry(Screens screens)
    {
        if (_flashOverlays.Count == 0)
            return;

        var all = screens.All;

        if (_flashOverlays.Count != all.Count)
        {
            foreach (var stale in _flashOverlays)
                stale.Close();
            _flashOverlays.Clear();
            _flashScreenSignature = null;
            _flashPoolTeardown?.Dispose();
            _flashPoolTeardown = null;
            return;
        }

        for (int i = 0; i < all.Count; i++)
            ApplyScreenGeometry(_flashOverlays[i], all[i]);

        _flashScreenSignature = BuildScreenSignature(all);
    }

    private static void ApplyScreenGeometry(ScreenFlashOverlay overlay, Screen screen)
    {
        var scaling = SafeScaling(screen);
        overlay.Width = screen.Bounds.Width / scaling;
        overlay.Height = screen.Bounds.Height / scaling;
        overlay.Position = screen.Bounds.Position;
    }

    private static string BuildScreenSignature(IReadOnlyList<Screen> screens) =>
        string.Join("|", screens.Select(s => $"{s.Bounds.X},{s.Bounds.Y},{s.Bounds.Width},{s.Bounds.Height},{s.Scaling}"));

    private static double SafeScaling(Screen screen)
    {
        var scaling = screen.Scaling;
        return double.IsFinite(scaling) && scaling > 0 ? scaling : 1.0;
    }

    private void ShowCard(string title, string message, int level, Color accentColor,
        string? dismissalTag = null, Action? onClosed = null)
    {
        try
        {
            var card = new NotificationCard { DataContext = new NotificationCardViewModel(title, message, level, accentColor) };
            card.Silenced += () => SilenceIfCurrent(card);
            card.Dismissed += userInitiated =>
            {
                SilenceIfCurrent(card);
                if (userInitiated && !string.IsNullOrEmpty(dismissalTag))
                    AlertEvaluationService.Instance.RecordClosedByUser(dismissalTag);
            };
            card.Closed += (_, _) =>
            {
                onClosed?.Invoke();
                if (_card != card) return;
                _card = null;
                EfficiencyModeService.SetNotificationVisible(false);
            };

            _card = card;
            CardShown?.Invoke(card);
            EfficiencyModeService.SetNotificationVisible(true);
            card.SetAnchor(AppSettings.Instance.NotificationPosition);
            PositionCard();
            card.Show();
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Failed to show notification card");
        }
    }

    private void SilenceIfCurrent(NotificationCard card)
    {
        if (_card == card) Silence();
    }

    private void Silence()
    {
        _playback?.Cancel();
        _playback?.Dispose();
        _playback = null;
        ClearOverlays();
    }

    private void CloseCard()
    {
        Silence();
        _card?.Close();
    }

    public void DismissAll()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(DismissAll);
            return;
        }

        CloseCard();
    }

    private void ClearOverlays()
    {
        foreach (var overlay in _flashOverlays)
            overlay.StopFlash();

        _flashPoolTeardown?.Dispose();
        _flashPoolTeardown = DispatcherTimer.RunOnce(TeardownFlashPool, FlashPoolIdle);
    }

    private void TeardownFlashPool()
    {
        _flashPoolTeardown = null;
        foreach (var overlay in _flashOverlays)
            overlay.Close();
        _flashOverlays.Clear();
        _flashScreenSignature = null;
    }

    private void PositionCard()
    {
        if (_card == null) return;
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
            return;

        var screen = desktop.MainWindow?.Screens.Primary;
        if (screen == null) return;

        var area = screen.WorkingArea;
        var scaling = SafeScaling(screen);
        _card.Position = ComputeCardPosition(area, AppSettings.Instance.NotificationPosition,
            GetScaledCardSize(_card, scaling), margin: (int)Math.Round(CardMargin * scaling));
    }

    private static PixelSize GetScaledCardSize(NotificationCard card, double scaling) => new(
        (int)Math.Round(card.Width * scaling),
        (int)Math.Round(card.Height * scaling));

    internal static PixelPoint ComputeCardPosition(PixelRect area, NotificationPosition position,
        PixelSize cardSize, int margin)
    {
        var (x, y) = ComputeUnclampedPosition(area, position, cardSize, margin);

        x = ClampToRange(x, area.X, area.Width, cardSize.Width);
        y = ClampToRange(y, area.Y, area.Height, cardSize.Height);

        return new PixelPoint(x, y);
    }

    private static (int X, int Y) ComputeUnclampedPosition(PixelRect area, NotificationPosition position,
        PixelSize cardSize, int margin)
    {
        var x = position switch
        {
            NotificationPosition.TopLeft or NotificationPosition.BottomLeft
                => area.X + margin,
            NotificationPosition.TopRight or NotificationPosition.BottomRight
                => area.X + area.Width - cardSize.Width - margin,
            _
                => area.X + (area.Width - cardSize.Width) / 2,
        };

        var y = IsBottomPosition(position)
            ? area.Y + area.Height - cardSize.Height - margin
            : area.Y + margin;

        return (x, y);
    }

    private static bool IsBottomPosition(NotificationPosition position) =>
        position is NotificationPosition.BottomLeft
            or NotificationPosition.BottomCenter
            or NotificationPosition.BottomRight;

    private static int ClampToRange(int value, int areaStart, int areaLength, int itemLength) =>
        Math.Clamp(value, areaStart, Math.Max(areaStart, areaStart + areaLength - itemLength));
}
