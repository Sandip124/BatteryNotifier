using System;
using System.Collections.Generic;

namespace BatteryNotifier.Avalonia.Models;

public sealed record PauseOption(string Label, TimeSpan? Duration);

public static class NotificationPauseOptions
{
    public static readonly IReadOnlyList<PauseOption> All =
    [
        new("30 minutes", TimeSpan.FromMinutes(30)),
        new("1 hour", TimeSpan.FromHours(1)),
        new("2 hours", TimeSpan.FromHours(2)),
        new("Until I turn it back on", null),
    ];
}
