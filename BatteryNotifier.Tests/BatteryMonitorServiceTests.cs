using BatteryNotifier.Core.Providers;
using BatteryNotifier.Core.Services;

namespace BatteryNotifier.Tests;

public class BatteryMonitorServiceTests
{
    private static BatteryInfo MakeStatus(int percent, BatteryPowerLineStatus powerLine = BatteryPowerLineStatus.Offline,
        BatteryChargeStatus charge = BatteryChargeStatus.High)
    {
        return new BatteryInfo
        {
            BatteryLifePercent = percent / 100f,
            PowerLineStatus = powerLine,
            BatteryChargeStatus = charge,
            BatteryLifeRemaining = -1
        };
    }

    [Fact]
    public void EvaluateBatteryChange_1PercentDrop_ShouldUpdateUI()
    {
        var last = MakeStatus(86);
        var current = MakeStatus(85);

        var result = BatteryMonitorService.EvaluateBatteryChange(last, current, forceCheck: false);

        Assert.True(result.ShouldUpdateUI, "1% drop should trigger UI update");
    }

    [Fact]
    public void EvaluateBatteryChange_1PercentRise_ShouldUpdateUI()
    {
        var last = MakeStatus(50);
        var current = MakeStatus(51);

        var result = BatteryMonitorService.EvaluateBatteryChange(last, current, forceCheck: false);

        Assert.True(result.ShouldUpdateUI);
    }

    [Fact]
    public void EvaluateBatteryChange_SameLevel_ShouldNotUpdateUI()
    {
        var last = MakeStatus(86);
        var current = MakeStatus(86);

        var result = BatteryMonitorService.EvaluateBatteryChange(last, current, forceCheck: false);

        Assert.False(result.ShouldUpdateUI, "No change = no UI update needed");
    }

    [Fact]
    public void EvaluateBatteryChange_GradualDrain_EveryPercentUpdatesUI()
    {
        BatteryInfo? last = MakeStatus(86, BatteryPowerLineStatus.Offline);

        for (int level = 85; level >= 72; level--)
        {
            var current = MakeStatus(level, BatteryPowerLineStatus.Offline);
            var result = BatteryMonitorService.EvaluateBatteryChange(last, current, forceCheck: false);

            Assert.True(result.ShouldUpdateUI, $"Drop to {level}% should update UI");
            Assert.False(result.ShouldFirePowerLineChanged, "Power line didn't change");
            Assert.Equal(level, result.CurrentLevel);

            last = current;
        }
    }

    [Fact]
    public void EvaluateBatteryChange_FirstCheck_ShouldUpdateUI()
    {
        var current = MakeStatus(75);

        var result = BatteryMonitorService.EvaluateBatteryChange(null, current, forceCheck: false);

        Assert.True(result.ShouldUpdateUI, "First check should always update UI");
    }

    [Fact]
    public void EvaluateBatteryChange_ForceCheck_AlwaysUpdatesUI()
    {
        var last = MakeStatus(86);
        var current = MakeStatus(86);

        var result = BatteryMonitorService.EvaluateBatteryChange(last, current, forceCheck: true);

        Assert.True(result.ShouldUpdateUI, "Force check should always update UI");
    }

    [Fact]
    public void EvaluateBatteryChange_PlugIn_FiresPowerLineChanged()
    {
        var last = MakeStatus(72, BatteryPowerLineStatus.Offline);
        var current = MakeStatus(72, BatteryPowerLineStatus.Online, BatteryChargeStatus.Charging);

        var result = BatteryMonitorService.EvaluateBatteryChange(last, current, forceCheck: false);

        Assert.True(result.ShouldUpdateUI);
        Assert.True(result.ShouldFirePowerLineChanged);
    }

    [Fact]
    public void EvaluateBatteryChange_Unplug_FiresPowerLineChanged()
    {
        var last = MakeStatus(86, BatteryPowerLineStatus.Online, BatteryChargeStatus.Charging);
        var current = MakeStatus(86, BatteryPowerLineStatus.Offline);

        var result = BatteryMonitorService.EvaluateBatteryChange(last, current, forceCheck: false);

        Assert.True(result.ShouldUpdateUI);
        Assert.True(result.ShouldFirePowerLineChanged);
    }

    [Fact]
    public void EvaluateBatteryChange_FirstCheckPluggedIn_NoPowerLineEvent()
    {
        var current = MakeStatus(50, BatteryPowerLineStatus.Online, BatteryChargeStatus.Charging);

        var result = BatteryMonitorService.EvaluateBatteryChange(null, current, forceCheck: false);

        Assert.True(result.ShouldUpdateUI);
        Assert.False(result.ShouldFirePowerLineChanged, "No previous state = no power line event");
    }

    [Fact]
    public void EvaluateBatteryChange_LevelChange_TriggersNotification()
    {
        var last = MakeStatus(50, BatteryPowerLineStatus.Offline, BatteryChargeStatus.Low);
        var current = MakeStatus(25, BatteryPowerLineStatus.Offline, BatteryChargeStatus.Low);

        var result = BatteryMonitorService.EvaluateBatteryChange(last, current, forceCheck: false);

        Assert.True(result.ShouldPublishNotification, "Level change should trigger notification evaluation");
    }

    [Fact]
    public void EvaluateBatteryChange_PowerLineChange_TriggersNotification()
    {
        var last = MakeStatus(96, BatteryPowerLineStatus.Offline, BatteryChargeStatus.High);
        var current = MakeStatus(96, BatteryPowerLineStatus.Online, BatteryChargeStatus.Charging);

        var result = BatteryMonitorService.EvaluateBatteryChange(last, current, forceCheck: false);

        Assert.True(result.ShouldPublishNotification, "Power line change should trigger notification evaluation");
    }

    [Fact]
    public void EvaluateBatteryChange_NoChange_DoesNotTriggerNotification()
    {
        var last = MakeStatus(50, BatteryPowerLineStatus.Offline, BatteryChargeStatus.Low);
        var current = MakeStatus(50, BatteryPowerLineStatus.Offline, BatteryChargeStatus.Low);

        var result = BatteryMonitorService.EvaluateBatteryChange(last, current, forceCheck: false);

        Assert.False(result.ShouldPublishNotification, "No change should not trigger notification");
        Assert.False(result.ShouldUpdateUI, "No change should not trigger UI update");
    }
}
