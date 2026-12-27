using BatteryNotifier.Core.Logger;
using Serilog;

namespace BatteryNotifier.Core.Services;

public sealed class NotificationService : IDisposable
{
    private static readonly Lazy<NotificationService> _instance =
        new Lazy<NotificationService>(() => new NotificationService());

    public static NotificationService Instance => _instance.Value;

    private static readonly ILogger Logger = BatteryNotifierAppLogger.ForContext("NotificationService");

    private readonly Dictionary<string, NotificationMessageEventArgs> _pendingNotifications =
        new Dictionary<string, NotificationMessageEventArgs>(StringComparer.OrdinalIgnoreCase);
    private readonly object _pendingLock = new object();

    private Timer? _flushTimer;
    private readonly object _flushTimerLock = new object();

    internal TimeSpan ThrottleInterval { get; set; } = TimeSpan.FromSeconds(2);

    private readonly object _lastNotificationTimeLock = new object();
    private DateTime _lastNotificationTime = DateTime.MinValue;

    private bool _disposed;
    private volatile bool _paused;

    public event EventHandler<NotificationMessageEventArgs>? NotificationReceived;

    private NotificationService() { }

    private DateTime _pausedAt;
    private TimeSpan? _pauseDuration;

    public event Action<bool>? PausedChanged;

    public void PauseNotifications(TimeSpan? duration)
    {
        _paused = true;
        _pausedAt = DateTime.UtcNow;
        _pauseDuration = duration;
        PausedChanged?.Invoke(true);
    }

    public void ResumeNotifications()
    {
        _paused = false;
        _pauseDuration = null;
        PausedChanged?.Invoke(false);
    }

    public bool IsPaused => _paused;

    public TimeSpan? PauseDuration => _pauseDuration;

    public DateTime? PauseResumesAt => _paused && _pauseDuration is { } d ? _pausedAt + d : null;

    private void AutoResumeIfExpired()
    {
        if (_paused && _pauseDuration is { } duration && (DateTime.UtcNow - _pausedAt) >= duration)
        {
            Logger.Information("Auto-resuming notifications after {Duration}", duration);
            ResumeNotifications();
        }
    }

    public void PublishNotification(NotificationMessageEventArgs notification)
    {
        AutoResumeIfExpired();

        if (_paused && notification.Priority < NotificationPriority.Critical)
        {
            Logger.Debug("Notification dropped — notifications paused by user (tag={Tag})", notification.Tag);
            return;
        }

        var tag = notification.Tag ?? "default";

        DateTime lastTime;
        lock (_lastNotificationTimeLock) { lastTime = _lastNotificationTime; }

        if (DateTime.UtcNow - lastTime < ThrottleInterval && notification.Priority < NotificationPriority.Critical)
        {
            lock (_pendingLock) { _pendingNotifications[tag] = notification; }
            ScheduleFlush();
            return;
        }

        Emit(notification);
    }

    public void ResetAllTrackers() => ClearPendingNotifications();

    private void ScheduleFlush()
    {
        lock (_flushTimerLock)
        {
            if (_flushTimer != null) return;

            _flushTimer = new Timer(_ =>
            {
                FlushPendingNotifications();
                lock (_flushTimerLock)
                {
                    _flushTimer?.Dispose();
                    _flushTimer = null;
                }
            }, null, (int)ThrottleInterval.TotalMilliseconds, Timeout.Infinite);
        }
    }

    private void Emit(NotificationMessageEventArgs notification)
    {
        lock (_lastNotificationTimeLock) { _lastNotificationTime = DateTime.UtcNow; }

        Logger.Information("Emitting notification: tag={Tag} message={Message}", notification.Tag, notification.Message);
        NotificationReceived?.Invoke(this, notification);
    }

    public void FlushPendingNotifications()
    {
        lock (_pendingLock)
        {
            if (_pendingNotifications.Count == 0) return;

            var highest = _pendingNotifications.Values.MaxBy(n => n.Priority);
            if (highest != null)
                Emit(highest);

            _pendingNotifications.Clear();
        }
    }

    public void ClearPendingNotifications()
    {
        lock (_pendingLock)
        {
            _pendingNotifications.Clear();
        }
    }

    public void Dispose()
    {
        lock (_flushTimerLock)
        {
            if (_disposed) return;
            _disposed = true;

            _flushTimer?.Dispose();
            _flushTimer = null;
        }

        ClearPendingNotifications();

        NotificationReceived = null;
    }
}

#pragma warning disable CA1710
public sealed class NotificationMessageEventArgs : EventArgs
#pragma warning restore CA1710
{
    public string Message { get; set; } = string.Empty;
    public string? Tag { get; set; }
    public NotificationPriority Priority { get; set; } = NotificationPriority.Normal;
}

public enum NotificationPriority
{
    Low = 0,
    Normal = 1,
    High = 2,
    Critical = 3
}

public enum InlineNotificationLevel
{
    Info,
    Success,
    Warning,
    Error
}
