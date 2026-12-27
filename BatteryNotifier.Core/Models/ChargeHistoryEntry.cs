namespace BatteryNotifier.Core.Models;

public readonly record struct ChargeHistoryEntry(long TimestampUnixSeconds, byte Percent, bool IsCharging);
