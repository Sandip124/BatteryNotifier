using BatteryNotifier.Core.Models;
using BatteryNotifier.Core.Providers;

namespace BatteryNotifier.Core.Services;

public sealed class AlertEvaluationService
{
    private static readonly Lazy<AlertEvaluationService> LazyInstance = new(() => new AlertEvaluationService());
    public static AlertEvaluationService Instance => LazyInstance.Value;

    private const int DebounceBuffer = 2;

    private const int RapidDropStep = 5;

    private static readonly TimeSpan[] BackoffIntervals =
    [
        TimeSpan.FromMinutes(2),
        TimeSpan.FromMinutes(5),
        TimeSpan.FromMinutes(10),
        TimeSpan.FromMinutes(15),
        TimeSpan.FromMinutes(30),
        TimeSpan.FromMinutes(45),
    ];

    private static TimeSpan SeverityCap(int level) => level switch
    {
        <= 10 => TimeSpan.FromMinutes(2),
        <= 20 => TimeSpan.FromMinutes(5),
        _ => TimeSpan.FromMinutes(15),
    };

    private static TimeSpan QuietAfterClose(int level) => level switch
    {
        <= 10 => TimeSpan.FromMinutes(5),
        <= 20 => TimeSpan.FromMinutes(15),
        _ => TimeSpan.FromMinutes(30),
    };

    internal Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

    private sealed class AlertState
    {
        public bool WasInside;
        public int FireCount;
        public int LastFireLevel;
        public DateTime LastFireTime;
        public DateTime? ClosedAt;
    }

    private readonly Dictionary<string, AlertState> _states = new(StringComparer.Ordinal);
    private readonly Lock _lock = new();

    private AlertEvaluationService() { }

    public List<BatteryAlert> EvaluateAlerts(
        IReadOnlyList<BatteryAlert> alerts,
        int currentLevel,
        BatteryPowerLineStatus powerStatus)
    {
        var triggered = new List<BatteryAlert>();
        var now = Clock();

        lock (_lock)
        {
            triggered.AddRange(alerts.Where(alert => alert.IsEnabled && ShouldFire(alert, currentLevel, powerStatus, now)));
        }

        return triggered;
    }

    private bool ShouldFire(
        BatteryAlert alert, int currentLevel,
        BatteryPowerLineStatus powerStatus, DateTime now)
    {
        var state = GetState(alert.Id);

        if (!IsInsideAlertRange(alert, currentLevel, powerStatus))
        {
            DisarmIfClearOfBuffer(state, alert, currentLevel);
            return false;
        }

        bool entered = !state.WasInside;
        bool fire = entered || ShouldRefire(state, currentLevel, now);
        state.WasInside = true;

        if (!fire) return false;

        if (entered) state.FireCount = 0;
        state.FireCount++;
        state.LastFireLevel = currentLevel;
        state.LastFireTime = now;
        state.ClosedAt = null;
        return true;
    }

    private AlertState GetState(string alertId)
    {
        if (!_states.TryGetValue(alertId, out var state))
        {
            state = new AlertState();
            _states[alertId] = state;
        }
        return state;
    }

    private static void DisarmIfClearOfBuffer(AlertState state, BatteryAlert alert, int currentLevel)
    {
        if (!state.WasInside) return;

        bool clearOfBuffer =
            currentLevel < alert.LowerBound - DebounceBuffer ||
            currentLevel > alert.UpperBound + DebounceBuffer;

        if (clearOfBuffer)
        {
            state.WasInside = false;
            state.FireCount = 0;
            state.ClosedAt = null;
        }
    }

    private static bool ShouldRefire(AlertState state, int currentLevel, DateTime now)
    {
        if (state.ClosedAt is { } closedAt)
            return now - closedAt >= QuietAfterClose(currentLevel);

        if (state.LastFireLevel - currentLevel >= RapidDropStep)
            return true;

        var index = Math.Clamp(state.FireCount - 1, 0, BackoffIntervals.Length - 1);
        var escalated = BackoffIntervals[index];
        var cap = SeverityCap(currentLevel);
        var interval = escalated < cap ? escalated : cap;

        return (now - state.LastFireTime) >= interval;
    }

    public int GetEscalationCount(string alertId)
    {
        lock (_lock)
            return _states.TryGetValue(alertId, out var s) ? Math.Max(0, s.FireCount - 1) : 0;
    }

    public void RecordClosedByUser(string alertId)
    {
        lock (_lock)
        {
            if (_states.TryGetValue(alertId, out var state))
                state.ClosedAt = Clock();
        }
    }

    public void StayQuietAfterPowerChange(
        IReadOnlyList<BatteryAlert> alerts,
        int currentLevel,
        BatteryPowerLineStatus powerStatus)
    {
        lock (_lock)
        {
            foreach (var alert in alerts.Where(a => a.IsEnabled && IsInsideAlertRange(a, currentLevel, powerStatus)))
            {
                var state = GetState(alert.Id);
                if (!state.WasInside) state.FireCount = 0;
                state.WasInside = true;
                state.ClosedAt = Clock();
            }
        }
    }

    private static bool IsInsideAlertRange(
        BatteryAlert alert,
        int currentLevel,
        BatteryPowerLineStatus powerStatus)
    {
        if (currentLevel < alert.LowerBound || currentLevel > alert.UpperBound)
            return false;

        bool pluggedIn = powerStatus == BatteryPowerLineStatus.Online;
        return alert.Tone switch
        {
            AlertTone.Full => pluggedIn,
            AlertTone.Low => !pluggedIn,
            _ => true,
        };
    }

    public void ResetAll()
    {
        lock (_lock)
        {
            _states.Clear();
        }
    }
}
