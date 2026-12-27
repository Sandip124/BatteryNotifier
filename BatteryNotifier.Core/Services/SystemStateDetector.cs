using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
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

    public static NotificationSuppressionState GetSuppressionState()
    {
        return new NotificationSuppressionState
        {
            IsDoNotDisturb = IsDoNotDisturbActive(),
            IsFullscreen = IsFullscreenAppActive()
        };
    }

    // macOS: this file is readable only with Full Disk Access.
    private static bool? IsFocusAsserted()
    {
        try
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var json = File.ReadAllText(Path.Combine(home, "Library", "DoNotDisturb", "DB", "Assertions.json"));
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            // macOS: some versions nest the records under "data".
            return HasActiveAssertions(root, "storeAssertionRecords")
                || (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array
                    && data.EnumerateArray().Any(entry => HasActiveAssertions(entry, "storeAssertionRecords")));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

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

#if WINDOWS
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

    // Windows: Focus Assist has no public API. See https://github.com/DCourtel/Windows_10_Focus_Assist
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
        // Windows: WNF_SHEL_QUIETHOURS_ACTIVE_PROFILE_CHANGED is 0 for off, 1 for priority only, 2 for
        // alarms only.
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

    [DllImport("/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool AXIsProcessTrusted();

    public static bool HasAccessibilityPermission()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            return true;

        try { return AXIsProcessTrusted(); }
        catch { return false; }
    }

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

    private static bool IsLinuxDndActive()
    {
        return IsLinuxDndViaKde() ?? IsLinuxDndViaGnome() ?? false;
    }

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

        // Linux: the D-Bus reply reads "variant  boolean true".
        if (output.Contains("boolean true", StringComparison.OrdinalIgnoreCase))
            return true;
        if (output.Contains("boolean false", StringComparison.OrdinalIgnoreCase))
            return false;

        return null;
    }

    private static bool? IsLinuxDndViaGnome()
    {
        var output = ProcessRunner.Run("gsettings", "get",
            "org.gnome.desktop.notifications", "show-banners");

        if (string.IsNullOrWhiteSpace(output)) return null;

        var trimmed = output.Trim();
        if (trimmed == "false") return true;
        if (trimmed == "true") return false;

        return null;
    }

    private static bool IsLinuxFullscreenActive()
    {
        // Linux: Wayland has no way to ask for the active window.
        var sessionType = Environment.GetEnvironmentVariable("XDG_SESSION_TYPE");
        if (sessionType != null && sessionType.Equals("wayland", StringComparison.OrdinalIgnoreCase))
            return false;

        var windowIdStr = ProcessRunner.Run("xdotool", "getactivewindow").Trim();
        if (string.IsNullOrEmpty(windowIdStr) || !long.TryParse(windowIdStr, out _))
            return false;

        var xpropOutput = ProcessRunner.Run("xprop", "-id", windowIdStr, "_NET_WM_STATE");
        return xpropOutput.Contains("_NET_WM_STATE_FULLSCREEN", StringComparison.Ordinal);
    }
}

public sealed class NotificationSuppressionState
{
    public bool IsDoNotDisturb { get; init; }
    public bool IsFullscreen { get; init; }

    public bool ShouldSuppressToast => IsDoNotDisturb || IsFullscreen;

    public bool ShouldSuppressSound => IsDoNotDisturb;
}
