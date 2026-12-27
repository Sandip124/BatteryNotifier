namespace BatteryNotifier.Core.Models;

public enum AlertTone { Neutral, Low, Full }

public sealed class BatteryAlert
{
    public const string FullBatteryId = "fullbatt";
    public const string LowBatteryId = "lowbatt_";

    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Label { get; set; } = string.Empty;
    public int LowerBound { get; set; }
    public int UpperBound { get; set; } = 100;
    public bool IsEnabled { get; set; } = true;
    public string? Sound { get; set; }
    public string? FlashColor { get; set; }

    public AlertTone Tone
    {
        get
        {
            var isLow = UpperBound <= 50 || LowerBound <= 5;
            var isFull = LowerBound >= 50 || UpperBound >= 95;

            if (isLow && isFull) return AlertTone.Neutral;
            if (isLow) return AlertTone.Low;
            if (isFull) return AlertTone.Full;
            return AlertTone.Neutral;
        }
    }
}
