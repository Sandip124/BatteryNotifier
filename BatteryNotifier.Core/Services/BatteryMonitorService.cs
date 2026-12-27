using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using BatteryNotifier.Core.Logger;
using BatteryNotifier.Core.Models;
using BatteryNotifier.Core.Providers;
using BatteryNotifier.Core.Store;
using BatteryNotifier.Core.Utils;
using Serilog;

namespace BatteryNotifier.Core.Services;

public sealed class BatteryMonitorService : IDisposable
{
    private static readonly Lazy<BatteryMonitorService> LazyInstance =
        new Lazy<BatteryMonitorService>(() => new BatteryMonitorService());

    public static BatteryMonitorService Instance => LazyInstance.Value;

    private readonly Lock _statusLock = new();
    private BatteryInfo? _lastPowerStatus;

    // Windows: WMI reports plugging in, not the level, so poll for it. On macOS the notification covers
    // both.
    private static readonly int DefaultPollMs =
        OperatingSystem.IsMacOS() ? 120_000
        : 60_000;

    private int _actualPollMs = DefaultPollMs;

    public event EventHandler? BatteryStatusChanged;

    public event EventHandler? PowerLineStatusChanged;

    private readonly ILogger _logger;
    private CancellationTokenSource? _cts;
#if WINDOWS
    private System.Management.ManagementEventWatcher? _powerEventWatcher;
#endif
    private int _macNotifyToken = -1;
    private int _macNotifyFd = -1;
    private Thread? _macNotifyThread;
    private bool _disposed;

    private BatteryMonitorService()
    {
        _logger = BatteryNotifierAppLogger.ForContext<BatteryMonitorService>();

        _ = AppSettings.Instance;

        CheckBatteryAndPowerStatus(forceCheck: false, publishNotifications: false);

        if (OperatingSystem.IsWindows())
        {
            InitializeWmiWatcher();
        }
        else if (OperatingSystem.IsMacOS())
        {
            InitializeMacPowerWatcher();
        }

        _cts = new CancellationTokenSource();
        _ = RunBatteryLevelMonitorAsync(_cts.Token);
    }

    [SupportedOSPlatform("windows")]
    private void InitializeWmiWatcher()
    {
#if WINDOWS
        try
        {
            var query = new System.Management.WqlEventQuery("SELECT * FROM Win32_PowerManagementEvent");
            var watcher = new System.Management.ManagementEventWatcher(query);
            watcher.EventArrived += OnWmiPowerEvent;
            watcher.Start();
            _powerEventWatcher = watcher;
            return;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to initialize WMI Power event watcher. Falling back to faster polling.");
        }
#endif
        _actualPollMs = 5_000;
        _logger.Information("WMI unavailable, using {Interval}ms polling fallback", _actualPollMs);
    }

#if WINDOWS
    [SupportedOSPlatform("windows")]
    private void OnWmiPowerEvent(object sender, System.Management.EventArrivedEventArgs e)
    {
        CheckBatteryAndPowerStatus(forceCheck: true);
    }
#endif

    [DllImport("libSystem.dylib")]
    private static extern int notify_register_file_descriptor(
        string name, ref int notify_fd, int flags, out int out_token);

    [DllImport("libSystem.dylib")]
    private static extern int notify_cancel(int token);

    [DllImport("libSystem.dylib", SetLastError = true)]
    private static extern nint read(int fd, byte[] buf, nint count);

    [DllImport("libSystem.dylib")]
    private static extern int close(int fd);

    private void InitializeMacPowerWatcher()
    {
        try
        {
            int fd = -1;
            var status = notify_register_file_descriptor(
                "com.apple.system.powersources.timeremaining",
                ref fd, 0, out var token);

            if (status != 0)
            {
                _logger.Warning("Failed to register Darwin power notify (status={Status}). " +
                                "Falling back to polling.", status);
                _actualPollMs = 5_000;
                _logger.Information("Darwin notify unavailable, using {Interval}ms polling fallback", _actualPollMs);
                return;
            }

            _macNotifyFd = fd;
            _macNotifyToken = token;

            _macNotifyThread = new Thread(MacPowerNotifyLoop)
            {
                Name = "MacPowerNotify",
                IsBackground = true
            };
            _macNotifyThread.Start();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to initialize macOS power source watcher.");
        }
    }

    private void MacPowerNotifyLoop()
    {
        // macOS: each notification is a 4 byte token on the file descriptor.
        var buf = new byte[4];
        while (!_disposed)
        {
            var bytesRead = read(_macNotifyFd, buf, 4);
            if (bytesRead <= 0 || _disposed) break;

            CheckBatteryAndPowerStatus(forceCheck: true);
        }
    }

    private async Task RunBatteryLevelMonitorAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(_actualPollMs));
        try
        {
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            {
                CheckBatteryAndPowerStatus();
            }
        }
        catch (OperationCanceledException ex)
        {
            _logger.Verbose(ex, "Battery level monitor stopped.");
        }
    }

    private void CheckBatteryAndPowerStatus(bool forceCheck = false, bool publishNotifications = true)
    {
        if (_disposed) return;

        var currentStatus = BatteryInfoProvider.GetBatteryInfo();

        if (currentStatus.BatteryChargeStatus is BatteryChargeStatus.NoSystemBattery or BatteryChargeStatus.Unknown)
        {
            UpdateBatteryManagerStore(currentStatus, Percent(currentStatus));
            return;
        }

        BatteryChangeResult change;
        lock (_statusLock)
        {
            change = EvaluateBatteryChange(_lastPowerStatus, currentStatus, forceCheck);
        }

        UpdateBatteryManagerStore(currentStatus, change.CurrentLevel);

        if (change.ShouldUpdateUI)
        {
            FireUIEvents(currentStatus, change);

            lock (_statusLock)
            {
                _lastPowerStatus = currentStatus;
            }

            if (change.ShouldFirePowerLineChanged)
                ResetNotificationTrackers();
        }

        if (!publishNotifications || !change.ShouldPublishNotification) return;

        if (change.ShouldFirePowerLineChanged && !AppSettings.Instance.AcAlerts)
            AlertEvaluationService.Instance.StayQuietAfterPowerChange(
                AppSettings.Instance.Alerts, change.CurrentLevel, currentStatus.PowerLineStatus);
        else
            PublishAlertNotifications(currentStatus, change.CurrentLevel);
    }

    private void FireUIEvents(BatteryInfo currentStatus, BatteryChangeResult change)
    {
        if (change.ShouldFirePowerLineChanged)
        {
            _logger.Information("Power line state changed: {Status} (battery {Level}%)",
                currentStatus.PowerLineStatus, change.CurrentLevel);
            PowerLineStatusChanged?.Invoke(this, EventArgs.Empty);
        }

        if (change.ShouldPublishNotification)
        {
            _logger.Information("Battery level changed: {Level}% ({ChargeStatus}, {PowerLine})",
                change.CurrentLevel, currentStatus.BatteryChargeStatus, currentStatus.PowerLineStatus);
        }

        BatteryStatusChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ResetNotificationTrackers()
    {
        if (!AppSettings.Instance.AcAlerts)
        {
            _logger.Information("AC Alerts disabled — not resetting notification trackers on power line change");
            return;
        }

        _logger.Information("Resetting notification trackers due to power line change");
        NotificationService.Instance.ClearPendingNotifications();
        AlertEvaluationService.Instance.ResetAll();
    }

    private void PublishAlertNotifications(BatteryInfo currentStatus, int currentLevel)
    {
        if (ShouldSuppressNotifications(currentStatus))
        {
            _logger.Information("Notification suppressed: macOS clamshell mode (lid closed) — charger must stay connected");
            return;
        }

        var triggered = AlertEvaluationService.Instance.EvaluateAlerts(
            AppSettings.Instance.Alerts, currentLevel, currentStatus.PowerLineStatus);

        if (triggered.Count == 0) return;

        var alert = SelectNarrowestAlert(triggered);
        var escalation = AlertEvaluationService.Instance.GetEscalationCount(alert.Id);
        var message = NotificationTemplates.GetAlertMessage(alert, currentLevel, escalation);

        _logger.Information("Publishing alert '{Label}' ({Id}) at {Level}%: {Message}",
            alert.Label, alert.Id, currentLevel, message);

        NotificationService.Instance.PublishNotification(new NotificationMessageEventArgs
        {
            Message = message,
            Tag = alert.Id,
            Priority = DeterminePriority(currentLevel, currentStatus.BatteryChargeStatus)
        });
    }

    private static BatteryAlert SelectNarrowestAlert(List<BatteryAlert> triggered) =>
        triggered.Count == 1
            ? triggered[0]
            : triggered.MinBy(a => a.UpperBound - a.LowerBound)!;

    private static NotificationPriority DeterminePriority(int currentLevel, BatteryChargeStatus chargeStatus) =>
        currentLevel <= 10 && chargeStatus != BatteryChargeStatus.Charging
            ? NotificationPriority.Critical
            : NotificationPriority.Normal;

    private static int Percent(BatteryInfo status) => (int)(status.BatteryLifePercent * 100);

    private static void UpdateBatteryManagerStore(BatteryInfo currentStatus, int currentLevel)
    {
        var chargeStatus = currentStatus.BatteryChargeStatus;
        bool isPluggedIn = currentStatus.PowerLineStatus == BatteryPowerLineStatus.Online &&
                           chargeStatus != BatteryChargeStatus.NoSystemBattery;

        var store = BatteryManagerStore.Instance;
        store.SetChargingState(chargeStatus == BatteryChargeStatus.Charging, isPluggedIn);
        store.SetBatteryState(currentLevel);
        store.SetBatteryLife(currentStatus.BatteryLifeRemaining);
        store.SetBatteryLifePercentage(Math.Round(currentStatus.BatteryLifePercent * 100, 0));
        store.SetHasNoBattery(chargeStatus == BatteryChargeStatus.NoSystemBattery);
        store.SetIsUnknown(chargeStatus == BatteryChargeStatus.Unknown);
    }

    private static bool ShouldSuppressNotifications(BatteryInfo status)
    {
        if (!OperatingSystem.IsMacOS()) return false;
        if (status.PowerLineStatus != BatteryPowerLineStatus.Online) return false;

        return IsClamshellMode();
    }

    internal static bool IsClamshellMode()
    {
        if (!OperatingSystem.IsMacOS()) return false;
        try
        {
            var output = ProcessRunner.Run("ioreg", "-r", "-k", "AppleClamshellState", "-d", "4");
            return !string.IsNullOrEmpty(output)
                && output.Contains("\"AppleClamshellState\" = Yes", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            Serilog.Log.Debug(ex, "Clamshell detection failed");
            return false;
        }
    }

    public void ForceCheck() => CheckBatteryAndPowerStatus(forceCheck: true);

    internal static BatteryChangeResult EvaluateBatteryChange(
        BatteryInfo? lastStatus, BatteryInfo currentStatus, bool forceCheck)
    {
        var currentLevel = Percent(currentStatus);
        var lastLevel = lastStatus != null ? Percent(lastStatus) : 0;

        bool powerLineChanged = lastStatus?.PowerLineStatus != currentStatus.PowerLineStatus;
        bool levelChanged = currentLevel != lastLevel;
        bool wasAlreadyTracking = lastStatus != null;

        bool shouldUpdateUI = forceCheck || powerLineChanged || levelChanged || !wasAlreadyTracking;
        bool realStateChange = powerLineChanged || levelChanged;

        return new BatteryChangeResult
        {
            ShouldUpdateUI = shouldUpdateUI,
            ShouldFirePowerLineChanged = powerLineChanged && wasAlreadyTracking,
            ShouldPublishNotification = realStateChange,
            CurrentLevel = currentLevel
        };
    }

    internal struct BatteryChangeResult
    {
        public bool ShouldUpdateUI;
        public bool ShouldFirePowerLineChanged;
        public bool ShouldPublishNotification;
        public int CurrentLevel;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;

#if WINDOWS
        if (OperatingSystem.IsWindows() && _powerEventWatcher != null)
        {
            _powerEventWatcher.EventArrived -= OnWmiPowerEvent;
            _powerEventWatcher.Dispose();
            _powerEventWatcher = null;
        }
#endif

        if (_macNotifyToken >= 0)
        {
            _ = notify_cancel(_macNotifyToken);
            _macNotifyToken = -1;
        }
        if (_macNotifyFd >= 0)
        {
            _ = close(_macNotifyFd);
            _macNotifyFd = -1;
        }
        // macOS: closing the file descriptor ends the blocking read.
        _macNotifyThread?.Join(3000);
        _macNotifyThread = null;

        BatteryStatusChanged = null;
        PowerLineStatusChanged = null;
    }
}
