using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using BatteryNotifier.Avalonia.ViewModels;
using BatteryNotifier.Avalonia.Views;
using BatteryNotifier.Avalonia.Views.Components;
using BatteryNotifier.Core.Services;
using CsCheck;

namespace BatteryNotifier.Tests;

[Collection("SharedState")]
public class UiTests
{
    public enum Action { OpenSettings, Back, AddAlert, RenameAlert, ToggleAlert, DarkTheme, LightTheme, Volume, OpenPause, ClosePause, WaitBriefly, WaitLonger }

    [Fact]
    public Task EveryScreen_Opens() => UiDriver.Run(async ui =>
    {
        ui.SaveScreenshot("main");

        Assert.True(ui.Click(ui.ButtonFor(ui.ViewModel.OpenPauseSheetCommand)));
        await UiDriver.Settle();
        ui.SaveScreenshot("pause");
        ui.ViewModel.IsPauseSheetOpen = false;
        await UiDriver.Settle();

        ui.ViewModel.IsHealthSheetOpen = true;
        await UiDriver.Settle();
        ui.SaveScreenshot("health");
        ui.ViewModel.IsHealthSheetOpen = false;
        await UiDriver.Settle();

        Assert.True(ui.Click(ui.ButtonFor(ui.ViewModel.NavigateToSettingsCommand)));
        await UiDriver.Settle();
        Assert.True(ui.SettingsPanel.IsVisible);
        Assert.Single(ui.All<SettingsView>());
        Assert.Equal(2, ui.All<AlertRow>().Count());
        ui.SaveScreenshot("settings");
    });

    [Fact]
    public Task RenamedAlert_IsSaved_WhenTheUserGoesBackAtOnce() => UiDriver.Run(async ui =>
    {
        await OpenSettings(ui);
        var settings = Settings(ui);
        Assert.True(ui.Click(ui.ButtonFor(settings.AddAlertCommand)));

        Assert.True(ui.Click(ui.ButtonWithTip("Rename alert")));
        ui.Type("Night");
        Assert.Contains("Night", settings.Alerts[2].Label, StringComparison.Ordinal);
        ui.Click(ui.ButtonFor(settings.BackCommand));
        await UiDriver.Settle();

        Assert.Contains("Night", UiDriver.SettingsOnDisk().Alerts[2].Label, StringComparison.Ordinal);
    });

    [Fact]
    public Task AlertCard_TakesTheChosenColor() => UiDriver.Run(async ui =>
    {
        await OpenSettings(ui);
        var alert = Settings(ui).Alerts[0];
        var row = ui.All<AlertRow>().First();
        var purple = row.GetVisualDescendants().OfType<ListBoxItem>().Single(item => item.DataContext is FlashColorOption { Name: "Purple" });

        Assert.True(ui.Click(purple));

        var shown = ui.All<Border>().Where(border => ReferenceEquals(border.DataContext, alert)
            && border.Background is ISolidColorBrush { Color: var color } && color == Color.Parse(alert.SelectedFlashColorOption.Hex));
        Assert.Contains(shown, border => border.Bounds.Height > row.Bounds.Height);
        Assert.Equal("Purple", alert.SelectedFlashColorOption.Name);
        ui.SaveScreenshot("alerts");

        alert.FlashColor = "not a color";
        Assert.Equal("Green", alert.SelectedFlashColorOption.Name);
    });

    [Fact]
    public Task AnAlert_CanBeSetToNoSound() => UiDriver.Run(async ui =>
    {
        await OpenSettings(ui);
        var alert = Settings(ui).Alerts[0];
        Assert.NotEqual(SoundPickerItem.NoSound, alert.SoundDisplayName);

        Assert.True(ui.Click(ui.ButtonFor(alert.OpenSoundPickerCommand)));
        await UiDriver.Settle();
        var picker = Assert.IsType<SoundPickerWindow>(Assert.Single(ui.Window.OwnedWindows));
        var items = picker.GetVisualDescendants().OfType<Button>().ToList();
        Assert.True(UiDriver.Click(picker, items.First(b => b is { Name: "SoundItemButton", DataContext: SoundPickerItem { HasSound: false } })));
        ui.SaveScreenshot("picker", picker);
        Assert.True(UiDriver.Click(picker, items.First(b => ReferenceEquals(b.Command, ((SoundPickerViewModel)picker.DataContext!).SelectCommand))));
        await UiDriver.Settle();

        Assert.Equal(SoundPickerItem.NoSound, alert.SoundDisplayName);
        Assert.Null(UiDriver.SettingsOnDisk().Alerts[0].Sound);
    });

    [Fact]
    public void AnySequenceOfActions_KeepsTheAppConsistent() =>
        Gen.Enum<Action>().Array[4, 10].Sample(actions =>
        {
            string? problem = null;
            UiDriver.Run(async ui =>
            {
                string[] seen = [.. AppSettings.Instance.Alerts.Select(alert => alert.Label)];
                foreach (var action in actions)
                {
                    await Do(ui, action);
                    if (ui.ViewModel.CurrentView is { } settings) seen = [.. settings.Alerts.Select(alert => alert.Label)];
                }
                await UiDriver.Settle();
                for (var tries = 0; tries < 100 && Unsaved(seen) is not null; tries++) await UiDriver.Wait(50);
                problem = Problem(ui, seen);
            }).GetAwaiter().GetResult();
            Assert.True(problem is null, problem);
        }, iter: 40, threads: 1);

    [Fact]
    public Task Settings_Open_WhenTheUserClicksTheGearRightAfterBack() => UiDriver.Run(async ui =>
    {
        await OpenSettings(ui);
        ui.Click(ui.ButtonFor(Settings(ui).BackCommand));
        await UiDriver.Wait(150);
        ui.ViewModel.NavigateToSettingsCommand.Execute().Subscribe();
        await UiDriver.Settle();

        Assert.NotNull(ui.ViewModel.CurrentView);
        Assert.True(ui.SettingsPanel.IsVisible);
    });

    [Fact]
    public Task PauseSheet_Opens_WhenTheUserClicksTheBellRightAfterClosingIt() => UiDriver.Run(async ui =>
    {
        var sheet = ui.Window.GetVisualDescendants().OfType<PauseDurationSheet>().Single();
        ui.ViewModel.IsPauseSheetOpen = true;
        await UiDriver.Settle();
        ui.ViewModel.IsPauseSheetOpen = false;
        await UiDriver.Wait(100);
        ui.ViewModel.IsPauseSheetOpen = true;
        await UiDriver.Settle();

        Assert.True(sheet.IsVisible);
    });

    private static string? Problem(UiDriver ui, string[] seen)
    {
        UiDriver.ThrowIfAnythingFailed();
        var showsSettings = ui.ViewModel.CurrentView is not null;
        if (ui.SettingsPanel.IsVisible != showsSettings)
            return $"settings panel visible: {ui.SettingsPanel.IsVisible}, settings open: {showsSettings}";
        if (ui.Window.GetVisualDescendants().OfType<PauseDurationSheet>().Single().IsVisible != ui.ViewModel.IsPauseSheetOpen)
            return $"the pause sheet should be open: {ui.ViewModel.IsPauseSheetOpen}";
        if (ui.ViewModel.IsPauseSheetOpen) return null;
        if (showsSettings && !ui.All<SettingsView>().Any()) return "the settings panel is empty";
        if (!showsSettings && !ui.Click(ui.ButtonFor(ui.ViewModel.NavigateToSettingsCommand))) return "the settings button is covered";

        if (Unsaved(seen) is { } unsaved) return unsaved;
        return AppSettings.Instance.Alerts.Count is var count and (< 2 or > 5) ? $"{count} alerts" : null;
    }

    private static string? Unsaved(string[] seen)
    {
        var inMemory = AppSettings.Instance;
        var onDisk = UiDriver.SettingsOnDisk();
        if (onDisk.AlertVolume != inMemory.AlertVolume) return "the volume was not saved";
        if (onDisk.ThemeMode != inMemory.ThemeMode) return "the theme was not saved";
        return onDisk.Alerts.Select(alert => alert.Label).SequenceEqual(seen)
            ? null
            : $"saved alerts: {string.Join(", ", onDisk.Alerts.Select(alert => alert.Label))}, on screen: {string.Join(", ", seen)}";
    }

    private static async Task Do(UiDriver ui, Action action)
    {
        if (action is Action.WaitBriefly or Action.WaitLonger)
        {
            await UiDriver.Wait(action == Action.WaitBriefly ? 60 : 215);
            return;
        }
        if (action == Action.ClosePause)
        {
            ui.ClickAt(new Point(200, 60));
            return;
        }
        if (action == Action.OpenPause)
        {
            ClickIfShown(ui, ui.ViewModel.OpenPauseSheetCommand);
            return;
        }
        if (action == Action.OpenSettings || ui.ViewModel.CurrentView is not { } settings)
        {
            ClickIfShown(ui, ui.ViewModel.NavigateToSettingsCommand);
            return;
        }

        switch (action)
        {
            case Action.Back: ClickIfShown(ui, settings.BackCommand); break;
            case Action.AddAlert: ClickIfShown(ui, settings.AddAlertCommand); break;
            case Action.DarkTheme: ClickIfShown(ui, settings.SetDarkThemeCommand); break;
            case Action.LightTheme: ClickIfShown(ui, settings.SetLightThemeCommand); break;
            case Action.Volume: settings.AlertVolume = (settings.AlertVolume + 37) % 101; break;
            case Action.RenameAlert:
                if (ui.All<Button>().FirstOrDefault(b => Equals(ToolTip.GetTip(b), "Rename alert")) is { } rename && ui.Click(rename))
                    ui.Type("x");
                break;
            case Action.ToggleAlert:
                if (ui.All<AlertRow>().FirstOrDefault()?.GetVisualDescendants().OfType<ToggleSwitch>().First() is { } toggle)
                    ui.Click(toggle);
                break;
        }
    }

    private static void ClickIfShown(UiDriver ui, object command)
    {
        if (ui.All<Button>().FirstOrDefault(button => ReferenceEquals(button.Command, command)) is { } button) ui.Click(button);
    }

    private static async Task OpenSettings(UiDriver ui)
    {
        Assert.True(ui.Click(ui.ButtonFor(ui.ViewModel.NavigateToSettingsCommand)), "The settings button is covered.");
        await UiDriver.Settle();
    }

    private static SettingsViewModel Settings(UiDriver ui) => ui.ViewModel.CurrentView!;
}
