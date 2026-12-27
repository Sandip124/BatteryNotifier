using System.Text.Json;
using System.Text.Json.Serialization;
using BatteryNotifier.Core.Logger;
using BatteryNotifier.Core.Models;
using BatteryNotifier.Core.Utils;
using Serilog;

namespace BatteryNotifier.Core.Services;

public sealed class AppSettings
{
    private static readonly Lazy<AppSettings> _instance = new(Load);
    public static AppSettings Instance => _instance.Value;

    private static readonly ILogger Logger = BatteryNotifierAppLogger.ForContext("AppSettings");

    private const string SettingsFileName = "appsettings.json";
    private readonly Lock _saveLock = new();
    private static string SettingsFilePath => Path.Combine(GetSettingsDirectory(), SettingsFileName);

    // Window Settings
    public bool StartMinimized { get; set; } = true;
    public int? WindowPositionX { get; set; }
    public int? WindowPositionY { get; set; }

    // Theme Settings
    public ThemeMode ThemeMode { get; set; } = ThemeMode.System;

    // Startup Settings
    public bool LaunchAtStartup { get; set; } = true;

    // Update Settings
    public bool AutoCheckForUpdates { get; set; } = true;

    // Multi-level alerts
    public List<BatteryAlert> Alerts { get; set; } = new();
    public int SettingsVersion { get; set; } = 1;

    // Screen flash for Avalonia-native notifications
    public bool ScreenFlashEnabled { get; set; } = true;
    
    /// <summary>Alert sound volume, 0–100. 0 = muted (no sound played).</summary>
    public int AlertVolume { get; set; } = 100;

    /// <summary>
    /// Alerts setting for charger plugged in or out
    /// </summary>
    public bool AcAlerts { get; set; } = true;

    // Notification card position on screen
    public NotificationPosition NotificationPosition { get; set; } = NotificationPosition.TopCenter;

    // App Identity
    public string AppId { get; set; } = Guid.NewGuid().ToString();

    // Fields of settings version 1 (app 4.0.x), read once by MigrateToAlerts and then dropped.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? FullBatteryNotification { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? LowBatteryNotification { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? FullBatteryNotificationValue { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? LowBatteryNotificationValue { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? FullBatteryNotificationMusic { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? LowBatteryNotificationMusic { get; set; }

    [JsonConstructor]
    internal AppSettings() { }

    private static string GetSettingsDirectory()
    {
        var settingsDir = Constants.AppDataDirectory;

        if (!Directory.Exists(settingsDir))
        {
            Directory.CreateDirectory(settingsDir);
        }

        return settingsDir;
    }

    internal static AppSettings Load()
    {
        var path = SettingsFilePath;
        try
        {
            if (File.Exists(path))
                return Read(File.ReadAllBytes(path));

            Logger.Information("No settings file found, creating defaults at {Path}", path);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to load settings, resetting to defaults. Path: {Path}", path);
        }

        var defaults = new AppSettings { Alerts = CreateDefaultAlerts(), SettingsVersion = 2 };
        defaults.Save();
        return defaults;
    }

    private static AppSettings Read(byte[] file)
    {
        AppSettings settings;
        var needsSave = false;
        try
        {
            settings = Parse(file);
        }
        catch (JsonException)
        {
            // Try JSON first: an encrypted file can start with any byte, including '{'.
            settings = Parse(EncryptedSettingsImport.Decrypt(file, GetSettingsDirectory()));
            needsSave = true;
        }

        settings.AlertVolume = Math.Clamp(settings.AlertVolume, 0, 100);
        if (settings.SettingsVersion < 2)
        {
            settings.MigrateToAlerts();
            needsSave = true;
        }
        foreach (var alert in settings.Alerts)
            alert.Sound = SanitizeSoundPath(alert.Sound);

        if (needsSave) settings.Save();
        Logger.Information("Settings loaded: v{Version}, {AlertCount} alerts", settings.SettingsVersion, settings.Alerts.Count);
        return settings;
    }

    // Reads through a stream because that overload accepts the byte order mark some editors add.
    private static AppSettings Parse(byte[] json)
    {
        var settings = JsonSerializer.Deserialize(new MemoryStream(json), AppSettingsJsonContext.Default.AppSettings)
                       ?? throw new JsonException("Settings file holds null");
        settings.Alerts ??= [];
        return settings;
    }

    public void Save()
    {
        lock (_saveLock)
        {
            try
            {
                var tmpPath = SettingsFilePath + ".tmp";
                File.WriteAllText(tmpPath, JsonSerializer.Serialize(this, AppSettingsJsonContext.Default.AppSettings));
                File.Move(tmpPath, SettingsFilePath, overwrite: true);
            }
            catch (Exception ex)
            {
                Logger.Warning(ex, "Failed to save settings — changes won't persist");
            }
        }
    }

    /// <summary>
    /// Validates sound paths loaded from settings JSON.
    /// Allows built-in sounds ("builtin:...") and absolute canonical file paths.
    /// Rejects anything else to prevent path traversal or injection from tampered settings.
    /// </summary>
    private static string? SanitizeSoundPath(string? path)
    {
        if (string.IsNullOrEmpty(path))
            return null;

        // Built-in sounds are safe — resolved via dictionary lookup
        if (path.StartsWith("builtin:", StringComparison.Ordinal))
            return path;

        // Custom library sounds — resolved via CustomSoundsLibrary
        if (path.StartsWith("custom:", StringComparison.Ordinal))
            return path;

        // Bundled editor's choice sounds — resolved via BundledSounds
        if (path.StartsWith("bundled:", StringComparison.Ordinal))
            return path;

        // Normalize to canonical form (resolves / vs \ on Windows, .., etc.) and require it
        // to still be an absolute path afterward.
        return FileSafety.TryCanonicalize(path, out var canonical) ? canonical : null;
    }

    private void MigrateToAlerts()
    {
        if (Alerts.Count == 0)
        {
            Alerts = CreateDefaultAlerts();
            var (full, low) = (Alerts[0], Alerts[1]);

            full.LowerBound = FullBatteryNotificationValue ?? 96;
            full.IsEnabled = FullBatteryNotification ?? true;
            full.Sound = FullBatteryNotificationMusic;

            low.UpperBound = LowBatteryNotificationValue ?? 25;
            low.IsEnabled = LowBatteryNotification ?? true;
            low.Sound = LowBatteryNotificationMusic;
        }

        FullBatteryNotification = LowBatteryNotification = null;
        FullBatteryNotificationValue = LowBatteryNotificationValue = null;
        FullBatteryNotificationMusic = LowBatteryNotificationMusic = null;
        SettingsVersion = 2;
    }

    public static List<BatteryAlert> CreateDefaultAlerts() =>
    [
        new BatteryAlert
        {
            Id = BatteryAlert.FullBatteryId,
            Label = "Full Battery",
            LowerBound = 80,
            UpperBound = 100,
            IsEnabled = true,
            Sound = "builtin:Harp",
            FlashColor = "#5FC08A"
        },
        new BatteryAlert
        {
            Id = BatteryAlert.LowBatteryId,
            Label = "Low Battery",
            LowerBound = 0,
            UpperBound = 25,
            IsEnabled = true,
            Sound = "builtin:Klaxon",
            FlashColor = "#E8574B"
        }
    ];
}

public enum ThemeMode
{
    System,
    Light,
    Dark
}

public enum NotificationPosition
{
    TopLeft,
    TopCenter,
    TopRight,
    BottomLeft,
    BottomCenter,
    BottomRight
}

[JsonSerializable(typeof(AppSettings))]
[JsonSourceGenerationOptions(WriteIndented = true)]
internal partial class AppSettingsJsonContext : JsonSerializerContext;
