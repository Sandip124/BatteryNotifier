using BatteryNotifier.Core.Services;

namespace BatteryNotifier.Core.Managers;

public sealed class InlineNotificationManager : IDisposable
{
    private static readonly Lazy<InlineNotificationManager> LazyInstance = new(() => new InlineNotificationManager());
    public static InlineNotificationManager Instance => LazyInstance.Value;

    private CancellationTokenSource? _dismissCts;
    private readonly Lock _lock = new();
    private bool _disposed;

    public string Message { get; private set; } = string.Empty;
    public InlineNotificationLevel Level { get; private set; }
    public bool IsVisible { get; private set; }

    public event Action? StateChanged;

    private InlineNotificationManager() { }

    public void Show(string message, InlineNotificationLevel level = InlineNotificationLevel.Info, int durationMs = 3000)
    {
        lock (_lock)
        {
            if (_disposed) return;

            _dismissCts?.Cancel();
            _dismissCts?.Dispose();

            Message = message;
            Level = level;
            IsVisible = true;

            var cts = new CancellationTokenSource();
            _dismissCts = cts;

            _ = AutoDismissAsync(durationMs, cts.Token);
        }

        StateChanged?.Invoke();
    }

    public void Dismiss()
    {
        lock (_lock)
        {
            _dismissCts?.Cancel();
            _dismissCts?.Dispose();
            _dismissCts = null;
            IsVisible = false;
        }

        StateChanged?.Invoke();
    }

    private async Task AutoDismissAsync(int durationMs, CancellationToken ct)
    {
        await Task.Delay(durationMs, ct).ConfigureAwait(false);

        lock (_lock)
        {
            if (ct.IsCancellationRequested) return;
            IsVisible = false;
        }

        StateChanged?.Invoke();
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            _dismissCts?.Cancel();
            _dismissCts?.Dispose();
            _dismissCts = null;
        }

        StateChanged = null;
    }
}
