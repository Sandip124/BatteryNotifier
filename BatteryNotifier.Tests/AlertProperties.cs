using System.Reflection;
using BatteryNotifier.Core.Models;
using BatteryNotifier.Core.Providers;
using BatteryNotifier.Core.Services;
using CsCheck;

namespace BatteryNotifier.Tests;

public class AlertProperties
{
    private sealed record Reading(int Level, bool PluggedIn, int MinutesLater, bool Closed);

    private static readonly Gen<BatteryAlert> Alerts =
        from bounds in Gen.Int[0, 100].Array[2]
        from enabled in Gen.Frequency((9, Gen.Const(true)), (1, Gen.Const(false)))
        select new BatteryAlert { Id = "a", LowerBound = bounds.Min(), UpperBound = bounds.Max(), IsEnabled = enabled };

    private static readonly Gen<Reading[]> Readings = Gen.Select(
        Gen.Int[0, 100], Gen.Bool, Gen.Int[0, 20], Gen.Bool,
        (level, pluggedIn, minutes, closed) => new Reading(level, pluggedIn, minutes, closed)).Array[1, 60];

    [Fact]
    public void Alert_FiresOnEntry_AndNeverStaysSilentPastTheCap_AndNeverRepeatsTooSoon() =>
        Gen.Select(Alerts, Readings).Sample((alert, readings) =>
        {
            var service = CreateService();
            var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            service.Clock = () => now;
            (DateTime Time, int Level, bool Closed)? lastFired = null;

            foreach (var reading in readings)
            {
                now += TimeSpan.FromMinutes(reading.MinutesLater);
                var power = reading.PluggedIn ? BatteryPowerLineStatus.Online : BatteryPowerLineStatus.Offline;
                var fired = service.EvaluateAlerts([alert], reading.Level, power).Count == 1;
                var relevant = alert.IsEnabled && reading.Level >= alert.LowerBound && reading.Level <= alert.UpperBound
                    && alert.Tone switch { AlertTone.Full => reading.PluggedIn, AlertTone.Low => !reading.PluggedIn, _ => true };

                if (fired && !relevant) return false;
                if (relevant && lastFired is null && !fired) return false;
                if (relevant && lastFired is { } last)
                {
                    var silence = now - last.Time;
                    var cap = BySeverity(reading.Level, 2, 5, 15);
                    var dropped = !last.Closed && last.Level - reading.Level >= 5;
                    var soonest = 2;
                    if (last.Closed) soonest = cap = BySeverity(reading.Level, 5, 15, 30);
                    if (!fired && (silence.TotalMinutes >= cap || dropped)) return false;
                    if (fired && !dropped && silence.TotalMinutes < soonest && !LeftTheRange(alert, readings, reading)) return false;
                }

                if (!fired) continue;
                lastFired = (now, reading.Level, reading.Closed);
                if (reading.Closed) service.RecordClosedByUser(alert.Id);
            }
            return true;
        });

    [Fact]
    public void LevelThatFlickersAtTheEdge_DoesNotFireAgain() =>
        Gen.Select(Gen.Int[20, 90], Gen.Int[-2, 2].Array[1, 40]).Sample((edge, flicker) =>
        {
            var service = CreateService();
            var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            service.Clock = () => now;
            var alert = new BatteryAlert { Id = "a", LowerBound = 0, UpperBound = edge };
            service.EvaluateAlerts([alert], edge, BatteryPowerLineStatus.Offline);

            return flicker.All(step => service.EvaluateAlerts([alert], edge + step, BatteryPowerLineStatus.Offline).Count == 0);
        });

    private static int BySeverity(int level, int critical, int low, int other) => level switch
    {
        <= 10 => critical,
        <= 20 => low,
        _ => other,
    };

    private static bool LeftTheRange(BatteryAlert alert, Reading[] readings, Reading until) =>
        readings.TakeWhile(r => !ReferenceEquals(r, until))
            .Any(r => r.Level < alert.LowerBound - 2 || r.Level > alert.UpperBound + 2);

    private static AlertEvaluationService CreateService() =>
        (AlertEvaluationService)Activator.CreateInstance(typeof(AlertEvaluationService),
            BindingFlags.Instance | BindingFlags.NonPublic, null, null, null)!;
}
