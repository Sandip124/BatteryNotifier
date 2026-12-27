using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia.Platform;

namespace BatteryNotifier.Avalonia.Services;

public static class BundledSounds
{
    public const string Prefix = "bundled:";

    private static readonly string CacheDir =
        Path.Combine(Core.Constants.AppTempDirectory, "bundled-sounds");

    private static readonly (string Name, string FileName, string Category)[] Catalog =
    [
        ("Rock N Roll", "FullBattery_RockNRoll.mp3", "Full Battery"),
        ("Admonition (Full)", "FullBattery_Admonition.mp3", "Full Battery"),
        ("Legacy (Full)", "BatteryFull_Legacy.wav", "Full Battery"),
        ("Snowy Glow", "LowBattery_Snowy_Glow.mp3", "Low Battery"),
        ("Admonition (Low)", "LowBattery_Admonition.mp3", "Low Battery"),
        ("Legacy (Low)", "BatteryLow_Legacy.wav", "Low Battery"),
    ];

    public static bool IsBundled(string? value) =>
        value != null && value.StartsWith(Prefix, StringComparison.Ordinal);

    public static string? GetFileName(string? value) =>
        IsBundled(value) ? value![Prefix.Length..] : null;

    public static string ToSettingsValue(string fileName) => Prefix + fileName;

    public static string? Resolve(string? settingsValue)
    {
        var fileName = GetFileName(settingsValue);
        if (string.IsNullOrEmpty(fileName))
            return null;

        if (fileName.Contains(Path.DirectorySeparatorChar) ||
            fileName.Contains(Path.AltDirectorySeparatorChar) ||
            fileName.Contains('\0'))
            return null;

        Directory.CreateDirectory(CacheDir);
        var cachedPath = Path.Combine(CacheDir, fileName);
        if (File.Exists(cachedPath))
            return cachedPath;

        try
        {
            var uri = AssetUris.ForSound(fileName);
            using var stream = AssetLoader.Open(uri);
            using var fileStream = File.Create(cachedPath);
            stream.CopyTo(fileStream);
            return cachedPath;
        }
        catch
        {
            return null;
        }
    }

    public static IReadOnlyList<(string Name, string SettingsValue, string Category)> GetCatalog()
    {
        return Catalog
            .Select(s => (s.Name, ToSettingsValue(s.FileName), s.Category))
            .ToList();
    }
}
