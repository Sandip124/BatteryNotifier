namespace BatteryNotifier.Core.Models;

public readonly record struct WearHistoryEntry(long TimestampUnixSeconds, double HealthPercent, int? CycleCount);
