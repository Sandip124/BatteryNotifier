using System.Collections.Concurrent;
using BatteryNotifier.Core.Models;
using BatteryNotifier.Core.Services;

namespace BatteryNotifier.Tests;

[Collection("SharedState")]
public class BatteryHealthServiceTests
{
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(3);

    [Fact]
    public void FirstReading_ArrivesAtOnce_AndOpeningTheDetailsReadsAgain()
    {
        using var service = new BatteryHealthService(() => new BatteryHealthInfo { HealthPercent = 90 });
        using var readings = new BlockingCollection<BatteryHealthInfo>();
        service.HealthUpdated += (_, info) => readings.Add(info);

        service.Start();
        Assert.True(readings.TryTake(out _, Soon));
        Assert.False(readings.TryTake(out _, TimeSpan.FromMilliseconds(300)));

        service.SetActivePolling(true);
        Assert.True(readings.TryTake(out _, Soon));
    }

    [Fact]
    public void FirstReading_WithoutData_IsTriedAgainSoon()
    {
        var calls = 0;
        using var service = new BatteryHealthService(() => ++calls switch
        {
            1 => throw new IOException("not ready"),
            _ => new BatteryHealthInfo { HealthPercent = 90 },
        }) { FirstRetry = TimeSpan.FromMilliseconds(50) };
        using var readings = new BlockingCollection<BatteryHealthInfo>();
        service.HealthUpdated += (_, info) => readings.Add(info);

        service.Start();

        Assert.True(readings.TryTake(out var info, Soon));
        Assert.Equal(90, info.HealthPercent);
    }
}
