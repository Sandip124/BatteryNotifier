using System.Runtime.InteropServices;
using BatteryNotifier.Core.Logger;
using BatteryNotifier.Core.Utils;
using Serilog;

namespace BatteryNotifier.Core.Services;

public static class SystemStateDetector
{
    private static readonly ILogger Logger = BatteryNotifierAppLogger.ForContext("SystemStateDetector");

    public static bool IsDoNotDisturbActive()
    {
        try
        {
            if (OperatingSystem.IsMacOS())
                return MacAccessibility.IsFocusShownInMenuBar();

#if WINDOWS
            if (OperatingSystem.IsWindows())
                return IsWindowsDndActive();
#endif

            if (OperatingSystem.IsLinux())
                return IsLinuxDndActive();
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "Failed to detect Do Not Disturb state");
        }

        return false;
    }

    public static bool IsFullscreenAppActive()
    {
        try
        {
            if (OperatingSystem.IsMacOS())
                return MacAccessibility.IsFocusedWindowFullscreen();

#if WINDOWS
            if (OperatingSystem.IsWindows())
                return IsWindowsFullscreenActive();
#endif

            if (OperatingSystem.IsLinux())
                return IsLinuxFullscreenActive();
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "Failed to detect fullscreen state");
        }

        return false;
    }

#if WINDOWS
    // Windows: Do Not Disturb has no public API. This is WNF_SHEL_QUIETHOURS_ACTIVE_PROFILE_CHANGED, which
    // is 0 for off, 1 for priority only and 2 for alarms only.
    private const ulong QuietHoursProfile = 0x0D83063EA3BF1C75;

    [DllImport("ntdll.dll")]
    private static extern int NtQueryWnfStateData(
        in ulong stateName, IntPtr typeId, IntPtr explicitScope, out uint changeStamp, out int buffer, ref int bufferSize);

    private static bool IsWindowsDndActive()
    {
        var size = sizeof(int);
        return NtQueryWnfStateData(QuietHoursProfile, IntPtr.Zero, IntPtr.Zero, out _, out var profile, ref size) == 0
            && profile > 0;
    }

    private enum UserNotificationState { Busy = 2, FullscreenDirect3D = 3, PresentationMode = 4 }

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out UserNotificationState state);

    private static bool IsWindowsFullscreenActive() =>
        SHQueryUserNotificationState(out var state) == 0
        && state is UserNotificationState.Busy or UserNotificationState.FullscreenDirect3D or UserNotificationState.PresentationMode;
#endif

    [DllImport("/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool AXIsProcessTrusted();

    public static bool HasAccessibilityPermission()
    {
        if (!OperatingSystem.IsMacOS())
            return true;

        try { return AXIsProcessTrusted(); }
        catch { return false; }
    }

    public static void OpenAccessibilitySettings()
    {
        if (!OperatingSystem.IsMacOS())
            return;

        ProcessRunner.Open("x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility");
    }

    private static bool IsLinuxDndActive()
    {
        // Linux: KDE answers "variant  boolean true" here. GNOME has no such property and keeps a setting.
        var kde = ProcessRunner.Run("dbus-send",
            "--session", "--print-reply",
            "--dest=org.freedesktop.Notifications",
            "/org/freedesktop/Notifications",
            "org.freedesktop.DBus.Properties.Get",
            "string:org.freedesktop.Notifications",
            "string:Inhibited");
        if (kde.Contains("boolean", StringComparison.Ordinal))
            return kde.Contains("boolean true", StringComparison.Ordinal);

        return ProcessRunner.Run("gsettings", "get", "org.gnome.desktop.notifications", "show-banners").Trim() == "false";
    }

    private static bool IsLinuxFullscreenActive()
    {
        // Linux: Wayland has no way to ask for the active window.
        var sessionType = Environment.GetEnvironmentVariable("XDG_SESSION_TYPE");
        if (sessionType != null && sessionType.Equals("wayland", StringComparison.OrdinalIgnoreCase))
            return false;

        // Linux: xprop answers "_NET_ACTIVE_WINDOW(WINDOW): window id # 0x3a00007".
        var activeWindow = ProcessRunner.Run("xprop", "-root", "_NET_ACTIVE_WINDOW").Split('#')[^1].Trim();
        return activeWindow.StartsWith("0x", StringComparison.Ordinal)
            && ProcessRunner.Run("xprop", "-id", activeWindow, "_NET_WM_STATE")
                .Contains("_NET_WM_STATE_FULLSCREEN", StringComparison.Ordinal);
    }
}
