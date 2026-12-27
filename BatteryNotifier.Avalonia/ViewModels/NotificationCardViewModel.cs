using System;
using System.Collections.Generic;
using Avalonia.Media;
using BatteryNotifier.Avalonia.Models;
using ReactiveUI;

namespace BatteryNotifier.Avalonia.ViewModels;

public sealed class NotificationCardViewModel(string title, string message, int batteryLevel, Color accentColor) : ReactiveObject
{
    public string Title { get; } = title;
    public string Message { get; } = message;
    public bool ShowPercent { get; } = batteryLevel >= 0;
    public int BatteryLevel { get; } = Math.Clamp(batteryLevel, 0, 100);
    public string BatteryPercent { get; } = batteryLevel >= 0 ? $"{batteryLevel}%" : "";
    public Color AccentColorValue { get; } = accentColor;
    public IBrush AccentBrush { get; } = new SolidColorBrush(accentColor);

    public static IReadOnlyList<PauseOption> PauseOptions => NotificationPauseOptions.All;

    public bool IsChoosingPause
    {
        get;
        set => this.RaiseAndSetIfChanged(ref field, value);
    }
}
