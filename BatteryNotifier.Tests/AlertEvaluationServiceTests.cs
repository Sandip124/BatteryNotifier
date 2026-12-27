using BatteryNotifier.Core.Models;
using BatteryNotifier.Core.Providers;
using BatteryNotifier.Core.Services;

namespace BatteryNotifier.Tests;

public class AlertEvaluationServiceTests
{
    private static AlertEvaluationService CreateService()
    {
        var ctor = typeof(AlertEvaluationService).GetConstructor(
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance,
            null, Type.EmptyTypes, null);
        return (AlertEvaluationService)ctor!.Invoke(null);
    }

    private static BatteryAlert MakeAlert(int lower, int upper, string id = "test1") =>
        new() { Id = id, Label = "Test", LowerBound = lower, UpperBound = upper, IsEnabled = true };

    [Fact]
    public void EnterRange_TriggersAlert()
    {
        var svc = CreateService();
        var alerts = new[] { MakeAlert(0, 25) };

        var triggered = svc.EvaluateAlerts(alerts, 20,
            BatteryPowerLineStatus.Offline);

        Assert.Single(triggered);
        Assert.Equal("test1", triggered[0].Id);
    }

    [Fact]
    public void StayInsideRange_DoesNotRetrigger()
    {
        var svc = CreateService();
        var alerts = new[] { MakeAlert(0, 25) };

        svc.EvaluateAlerts(alerts, 20, BatteryPowerLineStatus.Offline);

        var triggered = svc.EvaluateAlerts(alerts, 18,
            BatteryPowerLineStatus.Offline);

        Assert.Empty(triggered);
    }

    [Fact]
    public void ExitAndReenter_TriggersAgain()
    {
        var svc = CreateService();
        var alerts = new[] { MakeAlert(0, 25) };

        svc.EvaluateAlerts(alerts, 20, BatteryPowerLineStatus.Offline);

        svc.EvaluateAlerts(alerts, 30, BatteryPowerLineStatus.Offline);

        var triggered = svc.EvaluateAlerts(alerts, 20,
            BatteryPowerLineStatus.Offline);

        Assert.Single(triggered);
    }

    [Fact]
    public void Debounce_PreventsPrematureDisarm()
    {
        var svc = CreateService();
        var alerts = new[] { MakeAlert(0, 25) };

        svc.EvaluateAlerts(alerts, 20, BatteryPowerLineStatus.Offline);

        svc.EvaluateAlerts(alerts, 26, BatteryPowerLineStatus.Offline);

        var triggered = svc.EvaluateAlerts(alerts, 24,
            BatteryPowerLineStatus.Offline);

        Assert.Empty(triggered);
    }

    [Fact]
    public void DisabledAlert_IsIgnored()
    {
        var svc = CreateService();
        var alert = MakeAlert(0, 25);
        alert.IsEnabled = false;

        var triggered = svc.EvaluateAlerts(new[] { alert }, 20,
            BatteryPowerLineStatus.Offline);

        Assert.Empty(triggered);
    }

    [Fact]
    public void ResetAll_ClearsState()
    {
        var svc = CreateService();
        var alerts = new[] { MakeAlert(0, 25) };

        svc.EvaluateAlerts(alerts, 20, BatteryPowerLineStatus.Offline);

        svc.ResetAll();

        var triggered = svc.EvaluateAlerts(alerts, 20,
            BatteryPowerLineStatus.Offline);

        Assert.Single(triggered);
    }

    [Fact]
    public void RapidDrop_Retriggers_WhileInsideRange()
    {
        var svc = CreateService();
        var alerts = new[] { MakeAlert(0, 40) };

        svc.EvaluateAlerts(alerts, 30, BatteryPowerLineStatus.Offline);
        var triggered = svc.EvaluateAlerts(alerts, 25,
            BatteryPowerLineStatus.Offline);

        Assert.Single(triggered);
    }

    [Fact]
    public void SmallDrop_WithinInterval_DoesNotRetrigger()
    {
        var svc = CreateService();
        var alerts = new[] { MakeAlert(0, 40) };

        svc.EvaluateAlerts(alerts, 30, BatteryPowerLineStatus.Offline);
        var triggered = svc.EvaluateAlerts(alerts, 27,
            BatteryPowerLineStatus.Offline);

        Assert.Empty(triggered);
    }

    [Fact]
    public void IntervalElapsed_Retriggers_EvenWithoutDrop()
    {
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var svc = CreateService();
        svc.Clock = () => now;
        var alerts = new[] { MakeAlert(0, 40) };

        svc.EvaluateAlerts(alerts, 30, BatteryPowerLineStatus.Offline);
        now = now.AddMinutes(3);

        var triggered = svc.EvaluateAlerts(alerts, 30,
            BatteryPowerLineStatus.Offline);

        Assert.Single(triggered);
    }

    [Fact]
    public void WithinInterval_NoDrop_DoesNotRetrigger()
    {
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var svc = CreateService();
        svc.Clock = () => now;
        var alerts = new[] { MakeAlert(0, 40) };

        svc.EvaluateAlerts(alerts, 30, BatteryPowerLineStatus.Offline);
        now = now.AddMinutes(1);

        var triggered = svc.EvaluateAlerts(alerts, 30,
            BatteryPowerLineStatus.Offline);

        Assert.Empty(triggered);
    }

    [Fact]
    public void IgnoredDismissal_ResetsEscalation_ForEagerReminders()
    {
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var svc = CreateService();
        svc.Clock = () => now;
        var alerts = new[] { MakeAlert(0, 40) };

        svc.EvaluateAlerts(alerts, 30, BatteryPowerLineStatus.Offline);
        now = now.AddMinutes(3);
        svc.EvaluateAlerts(alerts, 30, BatteryPowerLineStatus.Offline);

        svc.RecordDismissal("test1", userInitiated: false);

        now = now.AddMinutes(3);
        var triggered = svc.EvaluateAlerts(alerts, 30,
            BatteryPowerLineStatus.Offline);

        Assert.Single(triggered);
    }

    [Fact]
    public void UserDismissal_KeepsEscalation_LongerBackoff()
    {
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var svc = CreateService();
        svc.Clock = () => now;
        var alerts = new[] { MakeAlert(0, 40) };

        svc.EvaluateAlerts(alerts, 30, BatteryPowerLineStatus.Offline);
        now = now.AddMinutes(3);
        svc.EvaluateAlerts(alerts, 30, BatteryPowerLineStatus.Offline);

        svc.RecordDismissal("test1", userInitiated: true);

        now = now.AddMinutes(3);
        var triggered = svc.EvaluateAlerts(alerts, 30,
            BatteryPowerLineStatus.Offline);

        Assert.Empty(triggered);
    }

    [Fact]
    public void GetEscalationCount_ReflectsDeliveredNotifications()
    {
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var svc = CreateService();
        svc.Clock = () => now;
        var alerts = new[] { MakeAlert(0, 40) };

        svc.EvaluateAlerts(alerts, 30, BatteryPowerLineStatus.Offline);
        Assert.Equal(0, svc.GetEscalationCount("test1"));

        now = now.AddMinutes(3);
        svc.EvaluateAlerts(alerts, 30, BatteryPowerLineStatus.Offline);
        Assert.Equal(1, svc.GetEscalationCount("test1"));
    }

    [Fact]
    public void LowAlert_WhilePluggedIn_DoesNotFire()
    {
        var svc = CreateService();
        var alerts = new[] { MakeAlert(0, 25) };

        var triggered = svc.EvaluateAlerts(alerts, 20, BatteryPowerLineStatus.Online);

        Assert.Empty(triggered);
    }

    [Fact]
    public void LowAlert_WhileUnplugged_Fires()
    {
        var svc = CreateService();
        var alerts = new[] { MakeAlert(0, 25) };

        var triggered = svc.EvaluateAlerts(alerts, 20, BatteryPowerLineStatus.Offline);

        Assert.Single(triggered);
    }

    [Fact]
    public void FullAlert_WhileUnplugged_DoesNotFire()
    {
        var svc = CreateService();
        var alerts = new[] { MakeAlert(80, 100) };

        var triggered = svc.EvaluateAlerts(alerts, 90, BatteryPowerLineStatus.Offline);

        Assert.Empty(triggered);
    }

    [Fact]
    public void FullAlert_WhilePluggedIn_Fires()
    {
        var svc = CreateService();
        var alerts = new[] { MakeAlert(80, 100) };

        var triggered = svc.EvaluateAlerts(alerts, 90, BatteryPowerLineStatus.Online);

        Assert.Single(triggered);
    }

    [Fact]
    public void NeutralCustomAlert_FiresRegardlessOfCharger()
    {
        Assert.Single(CreateService().EvaluateAlerts(
            new[] { MakeAlert(30, 70) }, 50, BatteryPowerLineStatus.Online));
        Assert.Single(CreateService().EvaluateAlerts(
            new[] { MakeAlert(30, 70) }, 50, BatteryPowerLineStatus.Offline));
    }

    [Fact]
    public void MultipleAlerts_IndependentTracking()
    {
        var svc = CreateService();
        var alerts = new[]
        {
            MakeAlert(0, 25, "low"),
            MakeAlert(80, 100, "high")
        };

        var triggered = svc.EvaluateAlerts(alerts, 20,
            BatteryPowerLineStatus.Offline);

        Assert.Single(triggered);
        Assert.Equal("low", triggered[0].Id);
    }
}
