using System.Text.Json;
using System.Text.Json.Serialization;
using BatteryNotifier.Core.Logger;
using BatteryNotifier.Core.Models;
using BatteryNotifier.Core.Utils;
using Serilog;

namespace BatteryNotifier.Core.Services;

public sealed class AppSettings
{
    private static readonly Lazy<AppSettings> LazyInstance = new(Load);
    public static AppSettings Instance => LazyInstance.Value;

    private static readonly ILogger Logger = BatteryNotifierAppLogger.ForContext("AppSettings");

    private const string SettingsFileName = "appsettings.json";
    private readonly Lock _saveLock = new();
    private static string SettingsFilePath => Path.Combine(GetSettingsDirectory(), SettingsFileName);

    public bool StartMinimized { get; set; } = true;
    public int? WindowPositionX { get; set; }
    public int? WindowPositionY { get; set; }

    public ThemeMode ThemeMode { get; set; } = ThemeMode.System;

    public bool LaunchAtStartup { get; set; } = true;

    public bool AutoCheckForUpdates { get; set; } = true;

    public List<BatteryAlert> Alerts { get; set; } = new();
    public int SettingsVersion { get; set; } = 1;

    public bool ScreenFlashEnabled { get; set; } = true;
    
    public int AlertVolume { get; set; } = 100;

    public bool AcAlerts { get; set; } = true;

    public NotificationPosition NotificationPosition { get; set; } = NotificationPosition.TopCenter;

    public string AppId { get; set; } = Guid.NewGuid().ToString();

    // Compat: settings version 1 (app 4.0.x). MigrateToAlerts reads these once and clears them.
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
            // Compat: an encrypted file can start with any byte, including '{', so try JSON first.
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

    // .NET: only the stream overload accepts the byte order mark that some editors add.
    private static AppSettings Parse(byte[] json)
    {
        var settings = JsonSerializer.Deserialize(new MemoryStream(json), AppSettingsJsonContext.Default.AppSettings)
                       ?? throw new JsonException("Settings file holds null");
        settings.Alerts ??= [];
        settings.Alerts.RemoveAll(alert => alert is null);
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

    private static string? SanitizeSoundPath(string? path)
    {
        if (string.IsNullOrEmpty(path))
            return null;

        if (path.StartsWith("builtin:", StringComparison.Ordinal))
            return path;

        if (path.StartsWith("custom:", StringComparison.Ordinal))
            return path;

        if (path.StartsWith("bundled:", StringComparison.Ordinal))
            return path;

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
