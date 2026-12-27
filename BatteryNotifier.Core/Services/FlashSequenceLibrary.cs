using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using BatteryNotifier.Core.Logger;
using BatteryNotifier.Core.Managers;
using BatteryNotifier.Core.Models;
using Serilog;

namespace BatteryNotifier.Core.Services;

public sealed class FlashSequenceLibrary
{
    private static readonly Lazy<FlashSequenceLibrary> LazyInstance = new(() => new FlashSequenceLibrary());
    public static FlashSequenceLibrary Instance => LazyInstance.Value;

    private static readonly ILogger Logger = BatteryNotifierAppLogger.ForContext("FlashSequenceLibrary");

    private readonly ConcurrentDictionary<string, FlashSequence?> _cache = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Task<FlashSequence?>> _inFlight = new(StringComparer.Ordinal);

    private static string CacheDir => Path.Combine(Constants.AppDataDirectory, "flash-sequences");

    private FlashSequenceLibrary() { }

    public FlashSequence? Get(string? soundSettingsValue) =>
        !string.IsNullOrEmpty(soundSettingsValue) && _cache.TryGetValue(soundSettingsValue, out var seq)
            ? seq
            : null;

    public Task<FlashSequence?> GetOrGenerateAsync(string? soundSettingsValue)
    {
        if (string.IsNullOrEmpty(soundSettingsValue))
            return Task.FromResult<FlashSequence?>(null);
        if (_cache.TryGetValue(soundSettingsValue, out var cached))
            return Task.FromResult(cached);

        return _inFlight.GetOrAdd(soundSettingsValue, GenerateAndCacheAsync);
    }

    public void EnsureGenerated(string? soundSettingsValue) => _ = GetOrGenerateAsync(soundSettingsValue);

    public void Invalidate(string? soundSettingsValue)
    {
        if (string.IsNullOrEmpty(soundSettingsValue)) return;

        _cache.TryRemove(soundSettingsValue, out _);
        TryDelete(CacheFilePath(soundSettingsValue));
    }

    private async Task<FlashSequence?> GenerateAndCacheAsync(string settingsValue)
    {
        try
        {
            var sequence = await Task.Run(() => LoadOrGenerate(settingsValue)).ConfigureAwait(false);
            _cache[settingsValue] = sequence;
            return sequence;
        }
        finally
        {
            _inFlight.TryRemove(settingsValue, out _);
        }
    }

    private static FlashSequence? LoadOrGenerate(string settingsValue)
    {
        var (hit, sequence) = TryLoadFromDisk(settingsValue);
        if (hit) return sequence;

        var generated = FlashSequenceGenerator.Generate(settingsValue);
        SaveToDisk(settingsValue, generated);
        return generated;
    }

    private static (bool Hit, FlashSequence? Sequence) TryLoadFromDisk(string settingsValue)
    {
        try
        {
            var path = CacheFilePath(settingsValue);
            if (!File.Exists(path)) return (false, null);

            var dto = JsonSerializer.Deserialize(File.ReadAllText(path), FlashSequenceJsonContext.Default.CachedSequence);
            if (dto == null || dto.Signature != ComputeSignature(settingsValue))
                return (false, null);

            var sequence = dto.Intensities is { Count: > 1 }
                ? new FlashSequence(dto.FrameIntervalMs, dto.Intensities)
                : null;
            return (true, sequence);
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "Failed to read cached flash sequence for {Sound}", settingsValue);
            return (false, null);
        }
    }

    private static void SaveToDisk(string settingsValue, FlashSequence? sequence)
    {
        try
        {
            Directory.CreateDirectory(CacheDir);
            var dto = new CachedSequence(
                settingsValue,
                ComputeSignature(settingsValue),
                sequence?.FrameIntervalMs ?? 0,
                sequence?.Intensities);

            var path = CacheFilePath(settingsValue);
            var temp = $"{path}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(dto, FlashSequenceJsonContext.Default.CachedSequence));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "Failed to persist flash sequence for {Sound}", settingsValue);
        }
    }

    private const string CacheVersion = "v5";

    private static string ComputeSignature(string settingsValue)
    {
        if (BuiltInSounds.IsBuiltIn(settingsValue) ||
            settingsValue.StartsWith("bundled:", StringComparison.OrdinalIgnoreCase))
            return $"{CacheVersion}:stable";

        try
        {
            var resolved = BuiltInSounds.Resolve(settingsValue);
            if (string.IsNullOrEmpty(resolved) || !File.Exists(resolved)) return $"{CacheVersion}:missing";
            var info = new FileInfo(resolved);
            return $"{CacheVersion}:{info.Length}:{info.LastWriteTimeUtc.Ticks}";
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "Failed to compute flash-sequence signature for {Sound}", settingsValue);
            return "unknown";
        }
    }

    private static string CacheFilePath(string settingsValue)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(settingsValue)));
        return Path.Combine(CacheDir, hash.ToLowerInvariant() + ".json");
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (IOException ex) { Logger.Debug(ex, "Could not delete cached flash sequence {Path}", path); }
        catch (UnauthorizedAccessException ex) { Logger.Debug(ex, "Could not delete cached flash sequence {Path}", path); }
    }
}

internal sealed record CachedSequence(
    string Source,
    string Signature,
    int FrameIntervalMs,
    IReadOnlyList<double>? Intensities);

[JsonSerializable(typeof(CachedSequence))]
[JsonSourceGenerationOptions(WriteIndented = false)]
internal partial class FlashSequenceJsonContext : JsonSerializerContext;
