using System.Globalization;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using BatteryNotifier.Core.Logger;
using BatteryNotifier.Core.Managers;
using BatteryNotifier.Core.Providers;
using BatteryNotifier.Core.Services;
using Serilog;

namespace BatteryNotifier.Core.Diagnostics;

public static class SystemDiagnostics
{
    private static readonly ILogger Logger = BatteryNotifierAppLogger.ForContext("SystemDiagnostics");

    private static readonly string[] MacTools = ["pmset", "ioreg", "afplay", "launchctl"];
    private static readonly string[] LinuxTools =
    [
        "paplay", "pw-play", "aplay", "mpv", "ffplay",
        "notify-send",
        "gsettings", "dbus-send", "dbus-monitor",
        "wmctrl", "xprop", "xdotool",
        "upower", "launchctl"
    ];

    public static DiagnosticsReport Collect(
        IReadOnlyList<DisplayInfo>? displays = null, bool includeLiveState = false)
    {
        var battery = BatteryInfoProvider.GetBatteryInfo();

        return new DiagnosticsReport(
            GeneratedAtUtc: DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            App: new AppInfo(
                Constants.AppName,
                Constants.ApplicationVersion,
                Constants.SourceRepositoryUrl),
            Runtime: new RuntimeInfo(
                RuntimeInformation.FrameworkDescription,
                RuntimeInformation.RuntimeIdentifier,
                RuntimeInformation.OSArchitecture.ToString(),
                RuntimeInformation.ProcessArchitecture.ToString(),
                Environment.Is64BitProcess,
                Environment.ProcessorCount,
                Math.Round(Environment.WorkingSet / 1024.0 / 1024.0, 1),
                GCSettings.IsServerGC,
                CultureInfo.CurrentCulture.Name,
                CultureInfo.CurrentUICulture.Name),
            Os: new OsInfo(
                RuntimeInformation.OSDescription,
                Environment.OSVersion.VersionString,
                PlatformName(),
                Environment.MachineName,
                TimeZoneInfo.Local.Id,
                TimeZoneInfo.Local.BaseUtcOffset.ToString()),
            Windows: OperatingSystem.IsWindows() ? CollectWindows() : null,
            Mac: OperatingSystem.IsMacOS() ? CollectMac() : null,
            Linux: OperatingSystem.IsLinux() ? CollectLinux() : null,
            Battery: new BatteryInfoDto(
                battery.BatteryChargeStatus.ToString(),
                battery.PowerLineStatus.ToString(),
                (int)Math.Round(battery.BatteryLifePercent * 100),
                battery.BatteryLifeRemaining,
                OperatingSystem.IsLinux() ? Directory.Exists("/sys/class/power_supply") : null),
            Audio: new AudioInfo(
                SoundManager.WindowsAudioCompiled,
                OperatingSystem.IsLinux() ? AvailableTools(LinuxTools).Where(IsAudioPlayer).ToArray() : []),
            Settings: CollectSettings(),
            Displays: displays,
            State: includeLiveState ? CollectLiveState() : null);
    }

    public static string WriteReport(IReadOnlyList<DisplayInfo>? displays = null, bool includeLiveState = false)
    {
        var dir = Path.Combine(Constants.AppDataDirectory, "Logs");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "diagnostics.json");

        try
        {
            var json = JsonSerializer.Serialize(Collect(displays, includeLiveState), DiagnosticsJsonContext.Default.DiagnosticsReport);
            File.WriteAllText(path, json);
            Logger.Information("Diagnostics report written to {Path}", path);
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Failed to write diagnostics report to {Path}", path);
        }

        return path;
    }

    private static string PlatformName()
    {
        if (OperatingSystem.IsWindows()) return "Windows";
        if (OperatingSystem.IsMacOS()) return "macOS";
        return OperatingSystem.IsLinux() ? "Linux" : "Other";
    }

    private static string DisplayServer(string? wayland, string? x11)
    {
        if (!string.IsNullOrEmpty(wayland)) return "Wayland";
        return string.IsNullOrEmpty(x11) ? "unknown" : "X11";
    }

    private static WindowsInfo CollectWindows() =>
        new(Environment.OSVersion.Version.ToString(), Environment.Is64BitOperatingSystem);

    private static MacInfo CollectMac() =>
        new(BatteryMonitorService.IsClamshellMode(),
            SystemStateDetector.HasAccessibilityPermission(),
            ToolAvailability(MacTools));

    private static LinuxInfo CollectLinux()
    {
        var wayland = Environment.GetEnvironmentVariable("WAYLAND_DISPLAY");
        var x11 = Environment.GetEnvironmentVariable("DISPLAY");
        return new LinuxInfo(
            Environment.GetEnvironmentVariable("XDG_SESSION_TYPE"),
            wayland,
            x11,
            Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP"),
            DisplayServer(wayland, x11),
            ReadLinuxDistro(),
            ReadFirstLine("/proc/sys/kernel/osrelease"),
            ToolAvailability(LinuxTools));
    }

    private static RuntimeState CollectLiveState()
    {
        try
        {
            var s = SystemStateDetector.GetSuppressionState();
            return new RuntimeState(s.IsDoNotDisturb, s.IsFullscreen);
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "Diagnostics: live state unavailable");
            return new RuntimeState(false, false);
        }
    }

    private static SettingsSnapshot? CollectSettings()
    {
        try
        {
            var s = AppSettings.Instance;
            return new SettingsSnapshot(
                s.ThemeMode.ToString(),
                s.NotificationPosition.ToString(),
                s.ScreenFlashEnabled,
                s.AlertVolume,
                s.LaunchAtStartup,
                StartupManager.IsStartupEnabled(),
                s.AcAlerts,
                s.Alerts.Count);
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "Diagnostics: settings snapshot unavailable");
            return null;
        }
    }

    private static Dictionary<string, bool> ToolAvailability(string[] commands) =>
        commands.ToDictionary(c => c, IsOnPath);

    private static string[] AvailableTools(string[] commands) =>
        commands.Where(IsOnPath).ToArray();

    private static bool IsAudioPlayer(string cmd) =>
        cmd is "paplay" or "pw-play" or "aplay" or "mpv" or "ffplay";

    private static bool IsOnPath(string command)
    {
        var pathVar = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(pathVar)) return false;

        return pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Any(dir => File.Exists(Path.Combine(dir, command)));
    }

    private static string? ReadLinuxDistro()
    {
        try
        {
            return File.ReadLines("/etc/os-release")
                .Where(line => line.StartsWith("PRETTY_NAME=", StringComparison.Ordinal))
                .Select(line => line["PRETTY_NAME=".Length..].Trim('"'))
                .FirstOrDefault();
        }
        catch (Exception ex) { Logger.Debug(ex, "Diagnostics: cannot read /etc/os-release"); }
        return null;
    }

    private static string? ReadFirstLine(string path)
    {
        try { return File.Exists(path) ? File.ReadLines(path).FirstOrDefault()?.Trim() : null; }
        catch { return null; }
    }
}

public sealed record DiagnosticsReport(
    string GeneratedAtUtc,
    AppInfo App,
    RuntimeInfo Runtime,
    OsInfo Os,
    WindowsInfo? Windows,
    MacInfo? Mac,
    LinuxInfo? Linux,
    BatteryInfoDto Battery,
    AudioInfo Audio,
    SettingsSnapshot? Settings,
    IReadOnlyList<DisplayInfo>? Displays,
    RuntimeState? State);

public sealed record AppInfo(string Name, string Version, string Repository);

public sealed record RuntimeInfo(
    string Framework, string RuntimeIdentifier,
    string OsArchitecture, string ProcessArchitecture,
    bool Is64BitProcess, int ProcessorCount, double WorkingSetMb,
    bool ServerGc, string Culture, string UiCulture);

public sealed record OsInfo(
    string Description, string Version, string Platform,
    string MachineName, string TimeZone, string UtcOffset);

public sealed record WindowsInfo(string OsVersion, bool Is64BitOs);

public sealed record MacInfo(
    bool ClamshellClosed, bool AccessibilityPermission,
    Dictionary<string, bool> Tools);

public sealed record LinuxInfo(
    string? SessionType, string? WaylandDisplay, string? X11Display,
    string? Desktop, string ServerGuess,
    string? Distro, string? Kernel, Dictionary<string, bool> Tools);

public sealed record BatteryInfoDto(
    string ChargeStatus, string PowerLineStatus, int PercentApprox,
    int SecondsRemaining, bool? SysfsPresent);

public sealed record AudioInfo(bool WindowsAudioCompiled, string[] LinuxPlayersAvailable);

public sealed record DisplayInfo(
    string? Name, int X, int Y, int Width, int Height, double Scaling, bool IsPrimary);

public sealed record SettingsSnapshot(
    string Theme, string NotificationPosition, bool ScreenFlashEnabled,
    int AlertVolume, bool LaunchAtStartup, bool StartupRegistered, bool AcAlerts, int AlertCount);

public sealed record RuntimeState(bool DndActive, bool FullscreenActive);

[JsonSerializable(typeof(DiagnosticsReport))]
[JsonSourceGenerationOptions(WriteIndented = true)]
internal partial class DiagnosticsJsonContext : JsonSerializerContext;
