using System.Diagnostics;
using BatteryNotifier.Core.Logger;
using BatteryNotifier.Core.Managers;
using BatteryNotifier.Core.Models;
using BatteryNotifier.Core.Utils;
using Serilog;

namespace BatteryNotifier.Core.Services;

public static class FlashSequenceGenerator
{
    private static readonly ILogger Logger = BatteryNotifierAppLogger.ForContext("FlashSequenceGenerator");

    private const int WindowMs = 25;
    private const int WindowsPerFrame = 2;
    private const int FrameIntervalMs = WindowMs * WindowsPerFrame;
    private const int MaxFrames = 6000;
    private const int DecodeTimeoutMs = 15_000;

    public static FlashSequence? Generate(string? soundSettingsValue)
    {
        try
        {
            var path = BuiltInSounds.Resolve(soundSettingsValue);
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                return null;

            if (path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
                return BuildSequence(AudioDecode.ReadWavMono(path, out var wavRate), wavRate);

            if (path.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase))
                return BuildSequence(AudioDecode.ReadMp3Mono(path, out var mp3Rate), mp3Rate);

            var tempWav = DecodeToWav(path);
            if (tempWav == null)
                return null;

            try
            {
                return BuildSequence(AudioDecode.ReadWavMono(tempWav, out var rate), rate);
            }
            finally
            {
                TryDelete(tempWav);
            }
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "Flash sequence generation failed for {Sound}", soundSettingsValue);
            return null;
        }
    }

    private static string? DecodeToWav(string source)
    {
        var cacheDir = Path.Combine(Constants.AppTempDirectory, "flashcache");
        Directory.CreateDirectory(cacheDir);
        var dest = Path.Combine(cacheDir, Guid.NewGuid().ToString("N") + ".wav");

        bool ok = OperatingSystem.IsMacOS()
            ? RunDecoder("afconvert", "-f", "WAVE", "-d", "LEI16", source, dest)
            : RunDecoder("ffmpeg", "-y", "-loglevel", "error", "-i", source, "-ac", "1", "-ar", "22050", dest);

        return ok && File.Exists(dest) ? dest : null;
    }

    private static bool RunDecoder(string command, params string[] args)
    {
        try
        {
            using var process = new Process();
            var psi = new ProcessStartInfo
            {
                FileName = Constants.ResolveCommand(command),
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (var arg in args)
                psi.ArgumentList.Add(arg);
            process.StartInfo = psi;
            process.Start();

            _ = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();

            if (!process.WaitForExit(DecodeTimeoutMs))
            {
                if (!process.HasExited) process.Kill();
                return false;
            }
            return process.ExitCode == 0;
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "Audio decode command unavailable/failed: {Command}", command);
            return false;
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException ex) { Logger.Debug(ex, "Could not delete temp decode file {Path}", path); }
        catch (UnauthorizedAccessException ex) { Logger.Debug(ex, "Could not delete temp decode file {Path}", path); }
    }

    private static FlashSequence? BuildSequence(IEnumerable<float> samples, int sampleRate)
    {
        int window = Math.Max(1, sampleRate * WindowMs / 1000);

        var rms = new List<double>();
        foreach (var chunk in samples.Chunk(window).Take(MaxFrames * WindowsPerFrame))
        {
            double sum = 0;
            foreach (var sample in chunk)
                sum += (double)sample * sample;
            rms.Add(Math.Sqrt(sum / chunk.Length));
        }
        if (rms.Count == 0) return null;

        var frames = new List<double>();
        for (int i = 0; i < rms.Count; i += WindowsPerFrame)
        {
            double peak = 0;
            for (int j = i; j < Math.Min(i + WindowsPerFrame, rms.Count); j++)
                peak = Math.Max(peak, rms[j]);
            frames.Add(peak);
        }

        const double attack = 0.6, release = 0.2;
        double smoothed = frames[0];
        for (int i = 0; i < frames.Count; i++)
        {
            var target = frames[i];
            smoothed += (target > smoothed ? attack : release) * (target - smoothed);
            frames[i] = smoothed;
        }

        double max = frames.Max();
        if (max <= 1e-4) return null;
        for (int i = 0; i < frames.Count; i++)
            frames[i] = Math.Pow(Math.Clamp(frames[i] / max, 0, 1), 0.7);

        return frames.Count > 1 ? new FlashSequence(FrameIntervalMs, frames) : null;
    }
}
