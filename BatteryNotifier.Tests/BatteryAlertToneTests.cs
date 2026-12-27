using BatteryNotifier.Core.Models;

namespace BatteryNotifier.Tests;

public class BatteryAlertToneTests
{
    private static BatteryAlert Alert(int lower, int upper) =>
        new() { LowerBound = lower, UpperBound = upper };

    [Theory]
    [InlineData(0, 25, AlertTone.Low)]
    [InlineData(0, 50, AlertTone.Low)]
    [InlineData(0, 85, AlertTone.Low)]
    [InlineData(96, 100, AlertTone.Full)]
    [InlineData(80, 100, AlertTone.Full)]
    [InlineData(50, 100, AlertTone.Full)]
    [InlineData(20, 80, AlertTone.Neutral)]
    [InlineData(0, 100, AlertTone.Neutral)]
    public void Tone_ClassifiesRange(int lower, int upper, AlertTone expected)
    {
        Assert.Equal(expected, Alert(lower, upper).Tone);
    }
}
