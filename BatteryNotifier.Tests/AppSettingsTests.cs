using System.Security.Cryptography;
using System.Text;
using BatteryNotifier.Core;
using BatteryNotifier.Core.Services;

namespace BatteryNotifier.Tests;

[Collection("AppSettings")]
public sealed class AppSettingsTests : IDisposable
{
    private static string SettingsPath => Path.Combine(Constants.AppDataDirectory, "appsettings.json");
    private static string KeyPath => Path.Combine(Constants.AppDataDirectory, ".settings.key");

    public AppSettingsTests() => Dispose();

    public void Dispose()
    {
        File.Delete(SettingsPath);
        File.Delete(KeyPath);
    }

    [Fact]
    public void Load_WithoutFile_CreatesDefaults()
    {
        var settings = AppSettings.Load();

        Assert.Equal(ThemeMode.System, settings.ThemeMode);
        Assert.Equal(100, settings.AlertVolume);
        Assert.True(settings.LaunchAtStartup);
        Assert.Collection(settings.Alerts,
            full => Assert.Equal((80, 100, "builtin:Harp"), (full.LowerBound, full.UpperBound, full.Sound)),
            low => Assert.Equal((0, 25, "builtin:Klaxon"), (low.LowerBound, low.UpperBound, low.Sound)));
        Assert.Equal(settings.AppId, AppSettings.Load().AppId);
    }

    [Fact]
    public void Save_ThenLoad_PreservesValues()
    {
        var settings = AppSettings.Load();
        settings.ThemeMode = ThemeMode.Light;
        settings.AlertVolume = 40;
        settings.AcAlerts = false;
        settings.NotificationPosition = NotificationPosition.BottomRight;
        settings.WindowPositionX = -12;
        settings.Alerts[1].UpperBound = 15;
        settings.Save();

        var loaded = AppSettings.Load();

        Assert.Equal(ThemeMode.Light, loaded.ThemeMode);
        Assert.Equal(40, loaded.AlertVolume);
        Assert.False(loaded.AcAlerts);
        Assert.Equal(NotificationPosition.BottomRight, loaded.NotificationPosition);
        Assert.Equal(-12, loaded.WindowPositionX);
        Assert.Equal(15, loaded.Alerts[1].UpperBound);
        Assert.Equal(settings.AppId, loaded.AppId);
    }

    [Theory]
    [InlineData(0x01)]
    [InlineData((byte)'{')] // the first byte is random, so one encrypted file in 256 looks like JSON
    public void Load_EncryptedFileOfOlderVersion_KeepsSettings(byte firstByte)
    {
        WriteEncrypted("""{"SettingsVersion":2,"AlertVolume":35,"Alerts":[{"Id":"a","Label":"Mine","LowerBound":40,"UpperBound":60}]}""", firstByte);

        var settings = AppSettings.Load();

        Assert.Equal(35, settings.AlertVolume);
        Assert.Equal("Mine", Assert.Single(settings.Alerts).Label);
        Assert.StartsWith("{", File.ReadAllText(SettingsPath), StringComparison.Ordinal);
        File.Delete(KeyPath);
        Assert.Equal("Mine", Assert.Single(AppSettings.Load().Alerts).Label);
    }

    [Fact]
    public void Load_Version1File_BecomesAlerts()
    {
        File.WriteAllText(SettingsPath, """
            {"SettingsVersion":1,"FullBatteryNotification":false,"FullBatteryNotificationValue":85,
             "LowBatteryNotificationValue":15,"LowBatteryNotificationMusic":"builtin:Pulse"}
            """);

        AppSettings.Load();
        var settings = AppSettings.Load(); // the second load reads the migrated file

        Assert.Equal(2, settings.SettingsVersion);
        Assert.Equal((85, false), (settings.Alerts[0].LowerBound, settings.Alerts[0].IsEnabled));
        Assert.Equal((15, true, "builtin:Pulse"), (settings.Alerts[1].UpperBound, settings.Alerts[1].IsEnabled, settings.Alerts[1].Sound));
        Assert.DoesNotContain("BatteryNotificationValue", File.ReadAllText(SettingsPath), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("{\"AlertVolume\":")]
    public void Load_UnreadableFile_ResetsToDefaults(string content)
    {
        File.WriteAllText(SettingsPath, content);

        Assert.Equal(2, AppSettings.Load().Alerts.Count);
    }

    [Fact]
    public void Load_FileEditedByHand_AcceptsByteOrderMark_AndClampsVolume()
    {
        File.WriteAllText(SettingsPath,
            """{"SettingsVersion":2,"AlertVolume":900,"Alerts":[{"Id":"a","Sound":"builtin:Zen"}]}""",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        var settings = AppSettings.Load();

        Assert.Equal(100, settings.AlertVolume);
        Assert.Equal("builtin:Zen", Assert.Single(settings.Alerts).Sound);
    }

    /// <summary>Writes the format of 4.2.1 on macOS and Linux: nonce, tag, ciphertext.</summary>
    private static void WriteEncrypted(string json, byte firstByte)
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var nonce = RandomNumberGenerator.GetBytes(12);
        nonce[0] = firstByte;
        var plain = Encoding.UTF8.GetBytes(json);
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        using (var aes = new AesGcm(key, 16)) aes.Encrypt(nonce, plain, cipher, tag);

        File.WriteAllBytes(KeyPath, key);
        File.WriteAllBytes(SettingsPath, [.. nonce, .. tag, .. cipher]);
    }
}
