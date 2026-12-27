using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using BatteryNotifier.Core.Logger;
using BatteryNotifier.Core.Utils;
using Serilog;

namespace BatteryNotifier.Core.Services;

/// <summary>
/// Detects OS-level states that affect notification delivery:
/// Do Not Disturb / Focus Assist, and fullscreen applications.
/// </summary>
public static class SystemStateDetector
{
    private static readonly ILogger Logger = BatteryNotifierAppLogger.ForContext("SystemStateDetector");

    /// <summary>
    /// Returns true if the OS is in Do Not Disturb / silent / Focus Assist mode.
    /// </summary>
    public static bool IsDoNotDisturbActive()
    {
        try
        {
            if (OperatingSystem.IsMacOS())
                return IsFocusAsserted() ?? MacAccessibility.IsFocusShownInMenuBar() ?? false;

#if WINDOWS
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                return IsWindowsFocusAssistActive();
#endif

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                return IsLinuxDndActive();

        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "Failed to detect Do Not Disturb state");
        }

        return false;
    }

    /// <summary>
    /// Returns true if a fullscreen application is currently in the foreground.
    /// </summary>
    public static bool IsFullscreenAppActive()
    {
        try
        {
            if (OperatingSystem.IsMacOS())
                return MacAccessibility.IsFocusedWindowFullscreen();

#if WINDOWS
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                return IsWindowsFullscreenActive();
#endif

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                return IsLinuxFullscreenActive();

        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "Failed to detect fullscreen state");
        }

        return false;
    }

    /// <summary>
    /// Returns combined state indicating whether notifications should be suppressed.
    /// </summary>
    public static NotificationSuppressionState GetSuppressionState()
    {
        return new NotificationSuppressionState
        {
            IsDoNotDisturb = IsDoNotDisturbActive(),
            IsFullscreen = IsFullscreenAppActive()
        };
    }

    // ── macOS ────────────────────────────────────────────────────

    /// <summary>
    /// Focus state from the assertions file, or null when macOS denies access to it
    /// (it does unless the app has Full Disk Access).
    /// </summary>
    private static bool? IsFocusAsserted()
    {
        try
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var json = File.ReadAllText(Path.Combine(home, "Library", "DoNotDisturb", "DB", "Assertions.json"));
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            // Some macOS versions nest the records under a "data" array.
            return HasActiveAssertions(root, "storeAssertionRecords")
                || (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array
                    && data.EnumerateArray().Any(entry => HasActiveAssertions(entry, "storeAssertionRecords")));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Checks if a JSON element contains a non-empty array property (active Focus assertions).
    /// </summary>
    private static bool HasActiveAssertions(JsonElement element, string propertyName)
    {
        if (element.TryGetProperty(propertyName, out var records)
            && records.ValueKind == JsonValueKind.Array
            && records.GetArrayLength() > 0)
        {
            return true;
        }

        return false;
    }

    // ── Windows ──────────────────────────────────────────────────

#if WINDOWS
    // P/Invoke declarations for fullscreen detection
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    private const int SM_CXSCREEN = 0;
    private const int SM_CYSCREEN = 1;

    // WNF (Windows Notification Facility) for Focus Assist / DND detection.
    // Stable across Windows 10 1803+ through Windows 11 24H2.
    // Source: https://github.com/DCourtel/Windows_10_Focus_Assist
    [DllImport("ntdll.dll")]
    private static extern int NtQueryWnfStateData(
        ref WNF_STATE_NAME stateName,
        IntPtr typeId,
        IntPtr explicitScope,
        out uint changeStamp,
        ref int buffer,
        ref int bufferSize);

    [StructLayout(LayoutKind.Sequential)]
    private struct WNF_STATE_NAME { public uint Data1; public uint Data2; }
#endif

#if WINDOWS
    private static bool IsWindowsFocusAssistActive()
    {
        // WNF_SHEL_QUIETHOURS_ACTIVE_PROFILE_CHANGED
        // Returns: 0 = OFF, 1 = PRIORITY_ONLY, 2 = ALARMS_ONLY
        try
        {
            var stateName = new WNF_STATE_NAME { Data1 = 0xA3BF1C75, Data2 = 0x0D83063E };
            int buffer = 0, bufferSize = sizeof(int);
            int status = NtQueryWnfStateData(ref stateName, IntPtr.Zero, IntPtr.Zero,
                out _, ref buffer, ref bufferSize);
            return status == 0 && buffer >= 1;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsWindowsFullscreenActive()
    {
        // Direct P/Invoke — no PowerShell subprocess needed
        try
        {
            var hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return false;
            if (!GetWindowRect(hwnd, out var rect)) return false;
            int w = GetSystemMetrics(SM_CXSCREEN);
            int h = GetSystemMetrics(SM_CYSCREEN);
            return rect.Left <= 0 && rect.Top <= 0 && rect.Right >= w && rect.Bottom >= h;
        }
        catch
        {
            return false;
        }
    }
#endif

    // ── macOS Accessibility Permission ──

    [DllImport("/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool AXIsProcessTrusted();

    /// <summary>
    /// Returns true if the app has macOS Accessibility permission.
    /// Returns true on non-macOS platforms (not applicable).
    /// </summary>
    public static bool HasAccessibilityPermission()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            return true;

        try { return AXIsProcessTrusted(); }
        catch { return false; }
    }

    /// <summary>
    /// Opens System Settings → Privacy → Accessibility so the user can grant permission.
    /// No-op on non-macOS platforms.
    /// </summary>
    public static void OpenAccessibilitySettings()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            return;

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = Constants.ResolveCommand("open"),
                UseShellExecute = false
            };
            psi.ArgumentList.Add("x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility");
            using var p = Process.Start(psi);
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Failed to open Accessibility settings");
        }
    }

    // ── Linux: DND + fullscreen detection ──

    /// <summary>
    /// Linux DND detection. Tries KDE D-Bus Inhibited property first,
    /// then falls back to GNOME gsettings show-banners.
    /// </summary>
    private static bool IsLinuxDndActive()
    {
        return IsLinuxDndViaKde() ?? IsLinuxDndViaGnome() ?? false;
    }

    /// <summary>KDE Plasma: org.freedesktop.Notifications.Inhibited property.</summary>
    private static bool? IsLinuxDndViaKde()
    {
        var output = ProcessRunner.Run("dbus-send",
            "--session", "--print-reply",
            "--dest=org.freedesktop.Notifications",
            "/org/freedesktop/Notifications",
            "org.freedesktop.DBus.Properties.Get",
            "string:org.freedesktop.Notifications",
            "string:Inhibited");

        if (string.IsNullOrWhiteSpace(output)) return null;

        // D-Bus reply: "variant  boolean true" or "variant  boolean false"
        if (output.Contains("boolean true", StringComparison.OrdinalIgnoreCase))
            return true;
        if (output.Contains("boolean false", StringComparison.OrdinalIgnoreCase))
            return false;

        return null; // Unexpected format or error (e.g., GNOME returns InvalidArgs)
    }

    /// <summary>GNOME: gsettings show-banners (false = DND active).</summary>
    private static bool? IsLinuxDndViaGnome()
    {
        var output = ProcessRunner.Run("gsettings", "get",
            "org.gnome.desktop.notifications", "show-banners");

        if (string.IsNullOrWhiteSpace(output)) return null;

        var trimmed = output.Trim();
        if (trimmed == "false") return true;  // banners off = DND on
        if (trimmed == "true") return false;

        return null;
    }

    /// <summary>
    /// Linux fullscreen detection via xprop + xdotool on X11.
    /// Returns false on Wayland (no reliable unprivileged API).
    /// </summary>
    private static bool IsLinuxFullscreenActive()
    {
        // Only works on X11 — xdotool/xprop don't work on native Wayland
        var sessionType = Environment.GetEnvironmentVariable("XDG_SESSION_TYPE");
        if (sessionType != null && sessionType.Equals("wayland", StringComparison.OrdinalIgnoreCase))
            return false;

        // Get active window ID
        var windowIdStr = ProcessRunner.Run("xdotool", "getactivewindow").Trim();
        if (string.IsNullOrEmpty(windowIdStr) || !long.TryParse(windowIdStr, out _))
            return false;

        // Check if it has _NET_WM_STATE_FULLSCREEN
        var xpropOutput = ProcessRunner.Run("xprop", "-id", windowIdStr, "_NET_WM_STATE");
        return xpropOutput.Contains("_NET_WM_STATE_FULLSCREEN", StringComparison.Ordinal);
    }
}

/// <summary>
/// Describes the current suppression state for notification delivery decisions.
/// </summary>
public sealed class NotificationSuppressionState
{
    public bool IsDoNotDisturb { get; init; }
    public bool IsFullscreen { get; init; }

    /// <summary>True if any suppression condition is active.</summary>
    public bool ShouldSuppressToast => IsDoNotDisturb || IsFullscreen;

    /// <summary>Sound should be suppressed in DND, but allowed in fullscreen (user may have headphones).</summary>
    public bool ShouldSuppressSound => IsDoNotDisturb;
}
