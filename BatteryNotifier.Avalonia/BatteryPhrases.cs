using BatteryNotifier.Core.Utils;

namespace BatteryNotifier.Avalonia;

internal static class BatteryPhrases
{
    private static readonly string[] DndMessages =
    [
        "Do Not Disturb is on — notifications are paused.",
        "Focus mode active — notifications won't show.",
        "DND enabled — you won't see battery alerts.",
        "Notifications silenced by Do Not Disturb.",
    ];

    public static string DndMessage() => Variety.Pick(DndMessages);
}
