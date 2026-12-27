using System.Text.Json;
using BatteryNotifier.Core.Models;
using BatteryNotifier.Core.Services;

namespace BatteryNotifier.Tests;

public class FlashSequenceTests
{
    [Fact]
    public void FlashSequence_ClampsIntensities_AndComputesDuration()
    {
        var seq = new FlashSequence(100, [-1.0, 0.5, 2.0]);

        Assert.Equal(0.0, seq.Intensities[0]);
        Assert.Equal(0.5, seq.Intensities[1]);
        Assert.Equal(1.0, seq.Intensities[2]);
        Assert.Equal(200, seq.DurationMs);
    }

    [Fact]
    public void FlashSequence_ClampsFrameInterval_ToAtLeastOne()
    {
        var seq = new FlashSequence(0, [0.1, 0.2]);
        Assert.True(seq.FrameIntervalMs >= 1);
    }

    [Theory]
    [InlineData(0, 0.0)]
    [InlineData(50, 0.5)]
    [InlineData(100, 1.0)]
    [InlineData(200, 0.4)]
    [InlineData(300, 0.2)]
    [InlineData(450, 0.5)]
    public void IntensityAt_InterpolatesFadesOverTheGapAndLoops(double ms, double expected)
    {
        var seq = new FlashSequence(100, [0.0, 1.0, 0.4]);

        Assert.Equal(expected, seq.IntensityAt(ms, loopGapMs: 200), precision: 6);
    }

    [Fact]
    public void Generate_BuiltInTone_ProducesSmoothNormalizedEnvelope()
    {
        var seq = FlashSequenceGenerator.Generate("builtin:Harp");

        Assert.NotNull(seq);
        Assert.True(seq!.Intensities.Count > 1);
        Assert.Equal(50, seq.FrameIntervalMs);
        Assert.All(seq.Intensities, v => Assert.InRange(v, 0.0, 1.0));
        Assert.Contains(seq.Intensities, v => v > 0.5);
    }

    [Fact]
    public void Generate_BuiltInTone_ReflectsLoudAndQuiet()
    {
        var seq = FlashSequenceGenerator.Generate("builtin:Klaxon");

        Assert.NotNull(seq);
        var min = seq!.Intensities.Min();
        var max = seq.Intensities.Max();
        Assert.True(max - min > 0.2, $"expected dynamic range, got {min:F2}..{max:F2}");
    }

    [Fact]
    public void Generate_UnknownSound_ReturnsNull()
    {
        Assert.Null(FlashSequenceGenerator.Generate("builtin:DoesNotExist"));
        Assert.Null(FlashSequenceGenerator.Generate(null));
    }

    [Fact]
    public async Task Library_GeneratesPersistsAndReloads_BuiltInEnvelope()
    {
        var lib = FlashSequenceLibrary.Instance;
        lib.Invalidate("builtin:Harp");

        var first = await lib.GetOrGenerateAsync("builtin:Harp");
        Assert.NotNull(first);
        Assert.True(first!.Intensities.Count > 1);

        var second = await lib.GetOrGenerateAsync("builtin:Harp");
        Assert.NotNull(second);
        Assert.Equal(first.Intensities.Count, second!.Intensities.Count);

        lib.Invalidate("builtin:Harp");
    }

    [Fact]
    public void CachedSequence_RoundTripsThroughSourceGeneratedJson()
    {
        var dto = new CachedSequence("builtin:Harp", "v2:stable", 50, [0.0, 0.5, 1.0]);

        var json = JsonSerializer.Serialize(dto, FlashSequenceJsonContext.Default.CachedSequence);
        var back = JsonSerializer.Deserialize(json, FlashSequenceJsonContext.Default.CachedSequence);

        Assert.NotNull(back);
        Assert.Equal(dto.Source, back!.Source);
        Assert.Equal(dto.Signature, back.Signature);
        Assert.Equal(dto.FrameIntervalMs, back.FrameIntervalMs);
        Assert.Equal(dto.Intensities, back.Intensities);
    }
}
