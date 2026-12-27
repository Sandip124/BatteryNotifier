namespace BatteryNotifier.Core.Models;

public sealed class FlashSequence
{
    public int FrameIntervalMs { get; }

    public IReadOnlyList<double> Intensities { get; }

    public int DurationMs => FrameIntervalMs * Math.Max(0, Intensities.Count - 1);

    public FlashSequence(int frameIntervalMs, IReadOnlyList<double> intensities)
    {
        FrameIntervalMs = Math.Max(1, frameIntervalMs);

        var clamped = new double[intensities.Count];
        for (int i = 0; i < intensities.Count; i++)
            clamped[i] = Math.Clamp(intensities[i], 0.0, 1.0);
        Intensities = clamped;
    }

    public double IntensityAt(double ms, int loopGapMs)
    {
        ms %= DurationMs + loopGapMs;
        if (ms > DurationMs)
            return Intensities[^1] * (1 - (ms - DurationMs) / loopGapMs);

        var position = ms / FrameIntervalMs;
        var i = Math.Min((int)position, Intensities.Count - 2);
        return Intensities[i] + (Intensities[i + 1] - Intensities[i]) * (position - i);
    }
}
