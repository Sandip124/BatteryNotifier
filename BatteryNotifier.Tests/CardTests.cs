using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using BatteryNotifier.Avalonia.Models;
using BatteryNotifier.Avalonia.Services;
using BatteryNotifier.Avalonia.Views;
using BatteryNotifier.Core.Managers;
using BatteryNotifier.Core.Models;
using BatteryNotifier.Core.Providers;
using BatteryNotifier.Core.Services;
using CsCheck;

namespace BatteryNotifier.Tests;

[Collection("SharedState")]
public class CardTests
{
    private static readonly BatteryAlert Alert = new() { Id = "card", Label = "Low Battery", LowerBound = 0, UpperBound = 25 };

    [Fact]
    public Task PauseOnTheCard_PausesForTheChosenTime_AndClosesTheCard() => UiDriver.Run(async ui =>
    {
        var card = await ShowCard();
        ui.SaveScreenshot("card", card);
        Assert.True(UiDriver.Click(card, Buttons(card).Single(b => Equals(ToolTip.GetTip(b), "Pause notifications"))));
        ui.SaveScreenshot("card-pause", card);

        var option = Buttons(card).Single(b => b.Tag is PauseOption { ShortLabel: "1 hour" });
        Assert.True(UiDriver.Click(card, option));
        await UiDriver.Settle();

        Assert.True(NotificationService.Instance.IsPaused);
        Assert.Equal(TimeSpan.FromHours(1), NotificationService.Instance.PauseDuration);
        Assert.False(card.IsVisible);
    });

    [Fact]
    public Task CloseOnTheCard_KeepsTheAlertQuiet() => UiDriver.Run(async _ =>
    {
        var alerts = AlertEvaluationService.Instance;
        var now = DateTime.UtcNow;
        alerts.ResetAll();
        alerts.Clock = () => now;
        try
        {
            Assert.Single(alerts.EvaluateAlerts([Alert], 24, BatteryPowerLineStatus.Offline));
            var card = await ShowCard();
            Assert.True(UiDriver.Click(card, Buttons(card).Single(b => Equals(ToolTip.GetTip(b), "Close"))));
            await UiDriver.Settle();
            Assert.False(card.IsVisible);

            now += TimeSpan.FromMinutes(20);
            Assert.Empty(alerts.EvaluateAlerts([Alert], 24, BatteryPowerLineStatus.Offline));
        }
        finally
        {
            alerts.Clock = () => DateTime.UtcNow;
            alerts.ResetAll();
        }
    });

    [Fact]
    public async Task Sound_StopsWhenCancelled_AndANewSoundReplacesTheOldOne()
    {
        var path = Path.ChangeExtension(Path.GetTempFileName(), ".wav");
        await File.WriteAllBytesAsync(path, TestAudio.Wav(new short[48000], channels: 1, extensible: false));
        using var sounds = new SoundManager();
        using var closed = new CancellationTokenSource();
        await closed.CancelAsync();
        var watch = Stopwatch.StartNew();

        await sounds.PlaySoundAsync(path, loop: true, cancellation: closed.Token);
        var first = sounds.PlaySoundAsync(path, loop: true);
        await Task.Delay(300);
        using var stop = new CancellationTokenSource();
        var second = sounds.PlaySoundAsync(path, loop: true, cancellation: stop.Token);
        await first;
        await stop.CancelAsync();
        await second;

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"took {watch.Elapsed}");
        File.Delete(path);
    }

    [Fact]
    public async Task Sound_ThatCannotBePlayed_IsNotTriedAgain()
    {
        var path = Path.ChangeExtension(Path.GetTempFileName(), ".wav");
        await File.WriteAllBytesAsync(path, new byte[200]);
        using var sounds = new SoundManager();

        await sounds.PlaySoundAsync(path, loop: true).WaitAsync(TimeSpan.FromSeconds(10));
        File.Delete(path);
    }

    [Fact]
    public void Card_StaysInsideTheScreen_AtAnyPositionSizeAndScale() =>
        Gen.Select(Gen.Int[-4000, 4000], Gen.Int[-4000, 4000], Gen.Int[1200, 6000], Gen.Int[700, 4000],
                Gen.Enum<NotificationPosition>(), Gen.Double[1, 3])
            .Sample((x, y, width, height, position, scale) =>
            {
                var area = new PixelRect(x, y, width, height);
                var size = new PixelSize((int)(356 * scale), (int)(104 * scale));
                var card = new PixelRect(NotificationDisplayService.ComputeCardPosition(area, position, size, (int)(20 * scale)), size);
                var center = card.X + card.Width / 2 - (area.X + area.Width / 2);
                var side = position is NotificationPosition.TopLeft or NotificationPosition.BottomLeft ? -1
                    : position is NotificationPosition.TopRight or NotificationPosition.BottomRight ? 1 : 0;
                return area.Contains(card.TopLeft) && card.Right <= area.Right && card.Bottom <= area.Bottom
                    && (side == 0 ? Math.Abs(center) <= 1 : Math.Sign(center) == side);
            });

    private static async Task<NotificationCard> ShowCard()
    {
        var shown = new TaskCompletionSource<NotificationCard>();
        var service = new NotificationDisplayService();
        service.CardShown += shown.SetResult;
        service.ShowNotification(new NotificationMessageEventArgs { Message = "Time to plug in.", Tag = Alert.Id }, Alert, dismissalTag: Alert.Id);
        await UiDriver.Settle();
        return await shown.Task;
    }

    private static IEnumerable<Button> Buttons(NotificationCard card) =>
        card.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible);
}
