using System.Text;
using System.Text.RegularExpressions;
using BatteryNotifier.Core;
using BatteryNotifier.Core.Models;
using BatteryNotifier.Core.Services;
using BatteryNotifier.Core.Utils;
using CsCheck;

namespace BatteryNotifier.Tests;

[Collection("SharedState")]
public partial class UntrustedInputProperties
{
    private static string SettingsPath => Path.Combine(Constants.AppDataDirectory, "appsettings.json");

    private static readonly Gen<string?> Text = Gen.OneOf(Gen.Const((string?)null), Gen.String.Select(s => (string?)s));

    private static readonly Gen<BatteryAlert> Alerts = Gen.Select(Text, Gen.Int, Gen.Int, Gen.Bool, Text,
        (label, lower, upper, enabled, color) => new BatteryAlert
        { Label = label ?? "", LowerBound = lower, UpperBound = upper, IsEnabled = enabled, FlashColor = color });

    [GeneratedRegex(@"https?://|www\.|\]\([^)]*\)|<[a-z][^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex MarkdownThatRenders();

    [Fact]
    public void Settings_SurviveARestart() =>
        Gen.Select(Alerts.List[0, 5], Gen.Int[0, 100], Gen.Enum<ThemeMode>(), Gen.Bool).Sample((alerts, volume, theme, flash) =>
        {
            var saved = new AppSettings
            { Alerts = alerts, AlertVolume = volume, ThemeMode = theme, ScreenFlashEnabled = flash, SettingsVersion = 2 };
            saved.Save();
            var loaded = AppSettings.Load();

            return loaded.AlertVolume == volume && loaded.ThemeMode == theme && loaded.ScreenFlashEnabled == flash
                && loaded.Alerts.Select(Describe).SequenceEqual(alerts.Select(Describe));
        }, threads: 1, iter: 300);

    [Fact]
    public void Settings_WithOneBadAlert_KeepTheRest() =>
        Gen.Select(Gen.Int[0, 100], AnyOf("null", "{}", "{\"Label\":null}", "{\"LowerBound\":-5,\"UpperBound\":900}"))
            .Sample((volume, badAlert) =>
            {
                File.WriteAllText(SettingsPath, $$"""{"SettingsVersion":2,"AlertVolume":{{volume}},"Alerts":[{{badAlert}}]}""");
                return AppSettings.Load().AlertVolume == volume;
            }, threads: 1, iter: 100);

    [Fact]
    public void Settings_FromAnyBytes_Load() =>
        Gen.OneOf(Gen.Byte.Array, Gen.String.Select(Encoding.UTF8.GetBytes)).Sample(bytes =>
        {
            File.WriteAllBytes(SettingsPath, bytes);
            return AppSettings.Load().AlertVolume is >= 0 and <= 100;
        }, threads: 1, iter: 300);

    [Fact]
    public void CrashReport_NeverContainsALinkOrTag() =>
        AnyOf("http://", "https://", "HTTPS://", "www.", "evil.com", "[a](", ")", "<b>", "<", ">", "![", " ", "\n", "x")
            .Array[1, 12].Sample(parts =>
            {
                var details = CrashReporter.BuildCrashReport(string.Concat(parts) + "END");
                var body = details[..(details.IndexOf("END", StringComparison.Ordinal) + 3)];
                return !MarkdownThatRenders().IsMatch(body.Replace(Constants.SourceRepositoryUrl, "", StringComparison.Ordinal));
            }, iter: 5000);

    [Fact]
    public void WavReader_ReadsBackWhatWasWritten() =>
        Gen.Select(Gen.Short.Array[0, 200], Gen.Int[1, 4], Gen.Bool).Sample((samples, channels, extensible) =>
        {
            var path = Path.GetTempFileName();
            try
            {
                File.WriteAllBytes(path, TestAudio.Wav(samples, channels, extensible));
                var expected = samples.Chunk(channels).Where(frame => frame.Length == channels)
                    .Select(frame => frame.Sum(s => s) / channels / 32768f);
                return AudioDecode.ReadWavMono(path, out var rate).SequenceEqual(expected) && rate == 48000;
            }
            finally { File.Delete(path); }
        }, iter: 300);

    [Fact]
    public void Flash_FromAnyFile_IsMissingOrStaysBetweenZeroAndOne() =>
        Gen.Select(AnyOf(".wav", ".mp3"), Gen.Short.Array[0, 9000], Gen.Byte.Array[0, 12], Gen.Int[0, 60])
            .Sample((extension, samples, garbage, position) =>
            {
                var path = Path.ChangeExtension(Path.GetTempFileName(), extension);
                try
                {
                    var file = TestAudio.Wav(samples, 1, extensible: false);
                    garbage.AsSpan().CopyTo(file.AsSpan(Math.Min(position, file.Length - garbage.Length)));
                    File.WriteAllBytes(path, file);
                    var flash = FlashSequenceGenerator.Generate(path);
                    return flash is null || flash.Intensities.All(frame => frame is >= 0 and <= 1);
                }
                finally { File.Delete(path); }
            }, iter: 300);

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(4000)]
    public void Flash_FromABrokenMp3_LeavesTheFileClosed(int length)
    {
        var path = Path.ChangeExtension(Path.GetTempFileName(), ".mp3");
        File.WriteAllBytes(path, new byte[length]);

        Assert.Null(FlashSequenceGenerator.Generate(path));

        File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None).Dispose();
        File.Delete(path);
    }

    private static Gen<T> AnyOf<T>(params T[] values) => Gen.Int[0, values.Length - 1].Select(i => values[i]);

    private static string Describe(BatteryAlert a) => $"{a.Id}|{a.Label}|{a.LowerBound}|{a.UpperBound}|{a.IsEnabled}|{a.FlashColor}";
}
