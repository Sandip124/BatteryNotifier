using System.Diagnostics;
using BatteryNotifier.Core.Utils;

namespace BatteryNotifier.Tests;

public class DebouncerTests
{
    private static readonly TimeSpan BusyMachine = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task Debounce_RapidCalls_ExecutesOnlyLast()
    {
        using var debouncer = new Debouncer();
        var executed = new TaskCompletionSource<int>();

        debouncer.Debounce(() => executed.TrySetResult(1), 100);
        debouncer.Debounce(() => executed.TrySetResult(2), 100);
        debouncer.Debounce(() => executed.TrySetResult(3), 100);

        Assert.Equal(3, await executed.Task.WaitAsync(BusyMachine));
    }

    [Fact]
    public async Task Debounce_FiresAfterInterval()
    {
        using var debouncer = new Debouncer();
        var executed = new TaskCompletionSource();
        var watch = Stopwatch.StartNew();

        debouncer.Debounce(executed.SetResult, 200);
        await executed.Task.WaitAsync(BusyMachine);

        Assert.True(watch.ElapsedMilliseconds >= 150, $"fired after {watch.Elapsed}");
    }

    [Fact]
    public async Task Dispose_CancelsPendingAction()
    {
        var debouncer = new Debouncer();
        bool executed = false;

        debouncer.Debounce(() => executed = true, 100);
        debouncer.Dispose();

        await Task.Delay(500);

        Assert.False(executed);
    }
}
