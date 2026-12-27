using Serilog;

namespace BatteryNotifier.Core.Utils
{
    public sealed class Debouncer : IDisposable
    {
        private Timer? _timer;
        private Action? _taskToRun;
        private readonly Lock _lock = new();
        private bool _disposed;

        public void Debounce(Action task, int interval = Constants.DefaultNotificationTimeout)
        {
            if (interval < 0)
                throw new ArgumentOutOfRangeException(nameof(interval), "Interval must be non-negative");

            ArgumentNullException.ThrowIfNull(task);

            lock (_lock)
            {
                if (_disposed) return;

                _taskToRun = task;
                _timer?.Dispose();

                _timer = new Timer(_ =>
                {
                    lock (_lock)
                    {
                        if (_disposed) return;
                        var action = _taskToRun;
                        _taskToRun = null;

                        try
                        {
                            action?.Invoke();
                        }
                        // .NET: an unhandled exception in a timer callback ends the process.
                        catch (Exception ex)
                        {
                            Log.Error(ex, "A delayed action failed");
                        }
                    }
                }, null, interval, Timeout.Infinite);
            }
        }

        public void Dispose()
        {
            lock (_lock)
            {
                _disposed = true;
                _timer?.Dispose();
                _timer = null;
                _taskToRun = null;
            }
        }
    }
}
