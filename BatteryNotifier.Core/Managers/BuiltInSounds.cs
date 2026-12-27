namespace BatteryNotifier.Core.Managers;

public static class BuiltInSounds
{
    public const string Prefix = "builtin:";
    private const int SampleRate = 44100;
    private const short BitsPerSample = 16;
    private const short Channels = 1;

    private static readonly string CacheDir =
        Path.Combine(Constants.AppTempDirectory, "sounds");

    private static readonly Dictionary<string, Func<short[]>> Generators = new()
    {
        ["Chime"] = GenerateChime,
        ["Alert"] = GenerateAlert,
        ["Beacon"] = GenerateBeacon,

        ["Zen"] = GenerateZen,
        ["Harp"] = GenerateHarp,
        ["Breeze"] = GenerateBreeze,
        ["Bloom"] = GenerateBloom,

        ["Pulse"] = GeneratePulse,
        ["Klaxon"] = GenerateKlaxon,
        ["Rattle"] = GenerateRattle,
    };

    public static IReadOnlyList<string> Names { get; } = new List<string>(Generators.Keys).AsReadOnly();

    public static bool IsBuiltIn(string? value) =>
        value != null && value.StartsWith(Prefix, StringComparison.Ordinal);

    public static string? GetName(string? value) =>
        IsBuiltIn(value) ? value![Prefix.Length..] : null;

    public static string ToSettingsValue(string name) => Prefix + name;

    public static Func<string, string?>? ExternalResolver { get; set; }

    public static string? Resolve(string? settingsValue)
    {
        if (string.IsNullOrEmpty(settingsValue))
            return null;

        if (CustomSoundsLibrary.IsCustom(settingsValue))
            return CustomSoundsLibrary.Resolve(settingsValue);

        if (!IsBuiltIn(settingsValue))
        {
            if (ExternalResolver != null)
            {
                var resolved = ExternalResolver(settingsValue);
                if (resolved != null) return resolved;
            }

            return settingsValue;
        }

        var name = GetName(settingsValue)!;
        return GetOrGenerate(name);
    }

    private const string CacheVersion = "v2";
    private const double RepeatGapSeconds = 0.35;
    private const int TargetFillMs = Constants.NotificationDurationMs + 2000;

    private static string? GetOrGenerate(string name)
    {
        if (!Generators.TryGetValue(name, out var generator))
            return null;

        Directory.CreateDirectory(CacheDir);
        var path = Path.Combine(CacheDir, $"{name}.{CacheVersion}.wav");

        if (File.Exists(path))
            return path;

        var samples = RepeatToFill(generator());
        var unfinished = $"{path}.{Guid.NewGuid():N}.tmp";
        WriteWav(unfinished, samples);
        try
        {
            File.Move(unfinished, path);
        }
        catch (IOException) when (File.Exists(path))
        {
            File.Delete(unfinished);
        }
        return path;
    }

    private static short[] RepeatToFill(short[] tone)
    {
        if (tone.Length == 0) return tone;

        int gapSamples = (int)(SampleRate * RepeatGapSeconds);
        int unit = tone.Length + gapSamples;
        long targetSamples = (long)SampleRate * TargetFillMs / 1000;
        int repeats = Math.Max(1, (int)Math.Ceiling((double)targetSamples / unit));

        var result = new short[repeats * unit];
        for (int r = 0; r < repeats; r++)
            Array.Copy(tone, 0, result, r * unit, tone.Length);

        return result;
    }

    private static short[] GenerateChime()
    {
        var duration = 0.6;
        var samples = new short[(int)(SampleRate * duration)];
        var half = samples.Length / 2;

        FillTone(samples, 0, half, 523.25, 0.5, fadeIn: 0.02, fadeOut: 0.08);
        FillTone(samples, half, samples.Length - half, 659.25, 0.5, fadeIn: 0.02, fadeOut: 0.15);

        return samples;
    }

    private static short[] GenerateAlert()
    {
        var duration = 0.8;
        var samples = new short[(int)(SampleRate * duration)];
        var beepLen = (int)(SampleRate * 0.15);
        var gapStart = beepLen;
        var gap = (int)(SampleRate * 0.1);

        FillTone(samples, 0, beepLen, 880.0, 0.6, fadeIn: 0.01, fadeOut: 0.03);
        FillTone(samples, gapStart + gap, beepLen, 880.0, 0.6, fadeIn: 0.01, fadeOut: 0.03);

        return samples;
    }

    private static short[] GenerateBeacon()
    {
        var noteLen = (int)(SampleRate * 0.2);
        var gap = (int)(SampleRate * 0.05);
        var total = noteLen * 3 + gap * 2;
        var samples = new short[total];

        var offset = 0;
        FillTone(samples, offset, noteLen, 523.25, 0.45, fadeIn: 0.01, fadeOut: 0.06);
        offset += noteLen + gap;
        FillTone(samples, offset, noteLen, 659.25, 0.45, fadeIn: 0.01, fadeOut: 0.06);
        offset += noteLen + gap;
        FillTone(samples, offset, noteLen, 783.99, 0.45, fadeIn: 0.01, fadeOut: 0.10);

        return samples;
    }

    private static short[] GenerateZen()
    {
        var duration = 2.0;
        var samples = new short[(int)(SampleRate * duration)];

        FillTone(samples, 0, samples.Length, 261.63, 0.25, fadeIn: 0.15, fadeOut: 1.2);
        MixTone(samples, 0, samples.Length, 392.0, 0.12, fadeIn: 0.3, fadeOut: 1.4);
        MixTone(samples, 0, samples.Length, 659.25, 0.05, fadeIn: 0.5, fadeOut: 1.0);

        return samples;
    }

    private static short[] GenerateHarp()
    {
        var noteLen = (int)(SampleRate * 0.35);
        var overlap = (int)(SampleRate * 0.15);
        var step = noteLen - overlap;
        var total = step * 3 + noteLen + (int)(SampleRate * 0.3);
        var samples = new short[total];

        double[] freqs = [783.99, 659.25, 523.25, 392.0];
        for (int i = 0; i < freqs.Length; i++)
        {
            var offset = i * step;
            var len = Math.Min(noteLen + (int)(SampleRate * 0.2), total - offset);
            MixTone(samples, offset, len, freqs[i], 0.3 - i * 0.03, fadeIn: 0.008, fadeOut: 0.35);
        }

        return samples;
    }

    private static short[] GenerateBreeze()
    {
        var duration = 1.5;
        var count = (int)(SampleRate * duration);
        var samples = new short[count];

        double startFreq = 261.63;
        double endFreq = 392.0;
        var fadeInSamples = (int)(0.2 * SampleRate);
        var fadeOutSamples = (int)(0.8 * SampleRate);

        for (int i = 0; i < count; i++)
        {
            double t = (double)i / SampleRate;
            double progress = (double)i / count;
            double ease = progress * progress * (3 - 2 * progress);
            double freq = startFreq + (endFreq - startFreq) * ease;

            double sample = Math.Sin(2 * Math.PI * freq * t) * 0.28;
            sample += Math.Sin(2 * Math.PI * freq * 2 * t) * 0.06;

            if (i < fadeInSamples)
                sample *= (double)i / fadeInSamples;
            else if (i > count - fadeOutSamples)
                sample *= (double)(count - i) / fadeOutSamples;

            samples[i] = ClampSample(sample);
        }

        return samples;
    }

    private static short[] GenerateBloom()
    {
        var chordLen = (int)(SampleRate * 0.8);
        var gap = (int)(SampleRate * 0.1);
        var total = chordLen * 2 + gap;
        var samples = new short[total];

        MixTone(samples, 0, chordLen, 261.63, 0.22, fadeIn: 0.08, fadeOut: 0.3);
        MixTone(samples, 0, chordLen, 329.63, 0.18, fadeIn: 0.12, fadeOut: 0.3);

        var offset2 = chordLen + gap;
        var len2 = total - offset2;
        MixTone(samples, offset2, len2, 392.0, 0.22, fadeIn: 0.06, fadeOut: 0.4);
        MixTone(samples, offset2, len2, 493.88, 0.16, fadeIn: 0.10, fadeOut: 0.4);

        return samples;
    }

    private static short[] GeneratePulse()
    {
        var beepLen = (int)(SampleRate * 0.1);
        var gapLen = (int)(SampleRate * 0.08);
        var total = beepLen * 3 + gapLen * 2 + (int)(SampleRate * 0.15);
        var samples = new short[total];

        double[] freqs = [784.0, 880.0, 988.0];
        for (int i = 0; i < 3; i++)
        {
            var offset = i * (beepLen + gapLen);
            FillTone(samples, offset, beepLen, freqs[i], 0.55, fadeIn: 0.005, fadeOut: 0.02);
        }

        return samples;
    }

    private static short[] GenerateKlaxon()
    {
        var buzzLen = (int)(SampleRate * 0.25);
        var gapLen = (int)(SampleRate * 0.1);
        var total = buzzLen * 2 + gapLen + (int)(SampleRate * 0.1);
        var samples = new short[total];

        FillTone(samples, 0, buzzLen, 220.0, 0.4, fadeIn: 0.005, fadeOut: 0.04);
        MixTone(samples, 0, buzzLen, 233.08, 0.3, fadeIn: 0.005, fadeOut: 0.04);

        var offset2 = buzzLen + gapLen;
        FillTone(samples, offset2, buzzLen, 246.94, 0.4, fadeIn: 0.005, fadeOut: 0.06);
        MixTone(samples, offset2, buzzLen, 261.63, 0.3, fadeIn: 0.005, fadeOut: 0.06);

        return samples;
    }

    private static short[] GenerateRattle()
    {
        var clickLen = (int)(SampleRate * 0.04);
        var gapLen = (int)(SampleRate * 0.03);
        var clickCount = 6;
        var total = (clickLen + gapLen) * clickCount + (int)(SampleRate * 0.1);
        var samples = new short[total];

        for (int i = 0; i < clickCount; i++)
        {
            var offset = i * (clickLen + gapLen);
            double freq = 988.0 - i * 80;
            double amp = 0.5 - i * 0.04;
            FillTone(samples, offset, clickLen, freq, amp, fadeIn: 0.002, fadeOut: 0.015);
            MixTone(samples, offset, clickLen, freq * 2.73, amp * 0.25, fadeIn: 0.001, fadeOut: 0.01);
        }

        return samples;
    }

    private static void FillTone(short[] buffer, int offset, int count,
        double frequency, double amplitude, double fadeIn, double fadeOut)
    {
        var fadeInSamples = (int)(fadeIn * SampleRate);
        var fadeOutSamples = (int)(fadeOut * SampleRate);

        for (int i = 0; i < count; i++)
        {
            double t = (double)i / SampleRate;
            double sample = Math.Sin(2 * Math.PI * frequency * t) * amplitude;

            if (i < fadeInSamples)
                sample *= (double)i / fadeInSamples;
            else if (i > count - fadeOutSamples)
                sample *= (double)(count - i) / fadeOutSamples;

            buffer[offset + i] = (short)(sample * short.MaxValue);
        }
    }

    private static void MixTone(short[] buffer, int offset, int count,
        double frequency, double amplitude, double fadeIn, double fadeOut)
    {
        var fadeInSamples = (int)(fadeIn * SampleRate);
        var fadeOutSamples = (int)(fadeOut * SampleRate);

        for (int i = 0; i < count && offset + i < buffer.Length; i++)
        {
            double t = (double)i / SampleRate;
            double sample = Math.Sin(2 * Math.PI * frequency * t) * amplitude;

            if (i < fadeInSamples)
                sample *= (double)i / fadeInSamples;
            else if (i > count - fadeOutSamples)
                sample *= (double)(count - i) / fadeOutSamples;

            double existing = buffer[offset + i] / (double)short.MaxValue;
            buffer[offset + i] = ClampSample(existing + sample);
        }
    }

    private static short ClampSample(double sample) =>
        (short)Math.Clamp(sample * short.MaxValue, short.MinValue, short.MaxValue);

    private static void WriteWav(string path, short[] samples)
    {
        using var fs = File.Create(path);
        using var bw = new BinaryWriter(fs);

        int dataSize = samples.Length * (BitsPerSample / 8);
        int fileSize = 36 + dataSize;

        bw.Write("RIFF"u8);
        bw.Write(fileSize);
        bw.Write("WAVE"u8);

        bw.Write("fmt "u8);
        bw.Write(16);
        bw.Write((short)1);
        bw.Write(Channels);
        bw.Write(SampleRate);
        bw.Write(SampleRate * Channels * BitsPerSample / 8);
        bw.Write((short)(Channels * BitsPerSample / 8));
        bw.Write(BitsPerSample);

        bw.Write("data"u8);
        bw.Write(dataSize);
        foreach (var sample in samples)
            bw.Write(sample);
    }
}
