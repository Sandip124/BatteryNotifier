using BatteryNotifier.Core.Services;

namespace BatteryNotifier.Tests;

public class NotificationTemplatesTests
{
    [Theory]
    [InlineData(5, 0)]
    [InlineData(10, 1)]
    [InlineData(15, 0)]
    [InlineData(20, 2)]
    [InlineData(30, 0)]
    [InlineData(25, 3)]
    public void GetLowBatteryMessage_ContainsBatteryLevel(int level, int escalation)
    {
        var message = NotificationTemplates.GetLowBatteryMessage(level, escalation);

        Assert.Contains($"{level}%", message);
        Assert.False(string.IsNullOrWhiteSpace(message));
    }

    [Theory]
    [InlineData(100, 0)]
    [InlineData(100, 2)]
    [InlineData(98, 0)]
    [InlineData(97, 1)]
    [InlineData(90, 0)]
    [InlineData(85, 3)]
    public void GetFullBatteryMessage_ContainsBatteryLevel(int level, int escalation)
    {
        var message = NotificationTemplates.GetFullBatteryMessage(level, escalation);

        Assert.Contains($"{level}%", message);
        Assert.False(string.IsNullOrWhiteSpace(message));
    }

    [Theory]
    [InlineData(5)]
    [InlineData(15)]
    [InlineData(30)]
    [InlineData(85)]
    [InlineData(98)]
    [InlineData(100)]
    public void Messages_StayCalm(int level)
    {
        var messages = from escalation in Enumerable.Range(0, 4)
                       from _ in Enumerable.Range(0, 20)
                       select level < 50
                           ? NotificationTemplates.GetLowBatteryMessage(level, escalation)
                           : NotificationTemplates.GetFullBatteryMessage(level, escalation);

        Assert.All(messages, message => Assert.DoesNotContain("!", message, StringComparison.Ordinal));
    }

    [Fact]
    public void GetLowBatteryMessage_CriticalLevel_HasUrgentTone()
    {
        var messages = Enumerable.Range(0, 20)
            .Select(_ => NotificationTemplates.GetLowBatteryMessage(5, 0))
            .Distinct()
            .ToList();

        Assert.All(messages, m =>
            Assert.True(
                m.Contains("critical", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("immediately", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("shut down", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("save", StringComparison.OrdinalIgnoreCase),
                $"Expected urgent tone in: {m}"));
    }

    [Fact]
    public void GetLowBatteryMessage_MildLevel_HasCasualTone()
    {
        var messages = Enumerable.Range(0, 20)
            .Select(_ => NotificationTemplates.GetLowBatteryMessage(30, 0))
            .Distinct()
            .ToList();

        Assert.All(messages, m =>
            Assert.DoesNotContain("critical", m, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void GetLowBatteryMessage_HighEscalation_ClampedGracefully()
    {
        var message = NotificationTemplates.GetLowBatteryMessage(15, 100);
        Assert.False(string.IsNullOrWhiteSpace(message));
    }

    [Fact]
    public void GetFullBatteryMessage_HighEscalation_ClampedGracefully()
    {
        var message = NotificationTemplates.GetFullBatteryMessage(100, 100);
        Assert.False(string.IsNullOrWhiteSpace(message));
    }

    [Fact]
    public void GetLowBatteryMessage_DifferentLevels_ProduceDifferentTemplates()
    {
        var criticalMessages = Enumerable.Range(0, 50)
            .Select(_ => NotificationTemplates.GetLowBatteryMessage(5, 0))
            .Distinct()
            .ToHashSet();

        var mildMessages = Enumerable.Range(0, 50)
            .Select(_ => NotificationTemplates.GetLowBatteryMessage(35, 0))
            .Distinct()
            .ToHashSet();

        Assert.Empty(criticalMessages.Intersect(mildMessages));
    }
}
