using BatteryNotifier.Core.Logger;
using Serilog;

namespace BatteryNotifier.Core.Services;

public sealed class NotificationService : IDisposable
{
    private static readonly Lazy<NotificationService> LazyInstance =
        new Lazy<NotificationService>(() => new NotificationService());

    public static NotificationService Instance => LazyInstance.Value;

    private static readonly ILogger Logger = BatteryNotifierAppLogger.ForContext("NotificationService");

    private readonly Dictionary<string, NotificationMessageEventArgs> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _lock = new();
    private Timer? _flushTimer;
    private DateTime _lastNotificationTime = DateTime.MinValue;
    private bool _disposed;
    private bool _paused;
    private DateTime _pausedAt;
    private TimeSpan? _pauseDuration;

    internal TimeSpan ThrottleInterval { get; set; } = TimeSpan.FromSeconds(2);

    public event EventHandler<NotificationMessageEventArgs>? NotificationReceived;

    public event Action<bool>? PausedChanged;

    private NotificationService() { }

    public void PauseNotifications(TimeSpan? duration)
    {
        lock (_lock)
        {
            _paused = true;
            _pausedAt = DateTime.UtcNow;
            _pauseDuration = duration;
            _pending.Clear();
        }
        Logger.Information("Notifications paused for {Duration}", duration?.ToString() ?? "as long as the user wants");
        PausedChanged?.Invoke(true);
    }

    public void ResumeNotifications()
    {
        lock (_lock)
        {
            _paused = false;
            _pauseDuration = null;
        }
        Logger.Information("Notifications resumed");
        PausedChanged?.Invoke(false);
    }

    public bool IsPaused { get { lock (_lock) return _paused; } }

    public TimeSpan? PauseDuration { get { lock (_lock) return _pauseDuration; } }

    public DateTime? PauseResumesAt
    {
        get { lock (_lock) return _paused && _pauseDuration is { } duration ? _pausedAt + duration : null; }
    }

    public void PublishNotification(NotificationMessageEventArgs notification)
    {
        if (PauseResumesAt is { } resumesAt && DateTime.UtcNow >= resumesAt)
        {
            Logger.Information("Pause is over — resuming notifications");
            ResumeNotifications();
        }

        lock (_lock)
        {
            if (notification.Priority < NotificationPriority.Critical)
            {
                if (_paused)
                {
                    Logger.Debug("Notification dropped — notifications paused by user (tag={Tag})", notification.Tag);
                    return;
                }

                if (DateTime.UtcNow - _lastNotificationTime < ThrottleInterval)
                {
                    _pending[notification.Tag ?? "default"] = notification;
                    if (!_disposed)
                        _flushTimer ??= new Timer(_ => FlushPendingNotifications(), null, ThrottleInterval, Timeout.InfiniteTimeSpan);
                    return;
                }
            }
            _lastNotificationTime = DateTime.UtcNow;
        }

        Emit(notification);
    }

    public void FlushPendingNotifications()
    {
        NotificationMessageEventArgs? highest;
        lock (_lock)
        {
            _flushTimer?.Dispose();
            _flushTimer = null;

            highest = _pending.Values.MaxBy(n => n.Priority);
            if (highest == null) return;

            _pending.Clear();
            _lastNotificationTime = DateTime.UtcNow;
        }

        Emit(highest);
    }

    private void Emit(NotificationMessageEventArgs notification)
    {
        Logger.Information("Emitting notification: tag={Tag} message={Message}", notification.Tag, notification.Message);
        NotificationReceived?.Invoke(this, notification);
    }

    public void ClearPendingNotifications()
    {
        lock (_lock) _pending.Clear();
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
            _flushTimer?.Dispose();
            _flushTimer = null;
            _pending.Clear();
        }

        NotificationReceived = null;
    }
}

public sealed class NotificationMessageEventArgs : EventArgs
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
