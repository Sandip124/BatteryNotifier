namespace BatteryNotifier.Core.Utils;

public static class TimeFormat
{
    public static string HoursMinutes(TimeSpan ts)
    {
        var h = (int)ts.TotalHours;
        return h > 0 ? $"{h}h {ts.Minutes}m" : $"{ts.Minutes}m";
    }

    public static string Ago(TimeSpan elapsed)
    {
        if (elapsed.TotalSeconds < 10) return "just now";
        if (elapsed.TotalMinutes < 1) return $"{(int)elapsed.TotalSeconds}s ago";
        return $"{(int)elapsed.TotalMinutes}m ago";
    }

    public static string Countdown(TimeSpan d)
    {
        var totalMinutes = (int)Math.Ceiling(d.TotalMinutes);
        var hours = totalMinutes / 60;
        var minutes = totalMinutes % 60;

        if (hours > 0)
            return minutes > 0 ? $"{hours}h {minutes}m" : $"{hours}h";
        return $"{minutes}m";
    }
}
