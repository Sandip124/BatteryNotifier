using System;
using System.Runtime.InteropServices;
using BatteryNotifier.Core.Logger;
using Serilog;

namespace BatteryNotifier.Avalonia.Services;

// Linux: input focus cannot be read reliably, so the answer is null there.
internal static class AppFocusTracker
{
    private static readonly ILogger Logger = BatteryNotifierAppLogger.ForContext("AppFocusTracker");

    public static bool? IsApplicationFocused()
    {
        if (OperatingSystem.IsWindows()) return IsWindowsAppFocused();
        if (OperatingSystem.IsMacOS()) return IsMacAppActive();
        return null;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    private static bool? IsWindowsAppFocused()
    {
        try
        {
            var hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return false;
            _ = GetWindowThreadProcessId(hwnd, out var pid);
            return pid == (uint)Environment.ProcessId;
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "Windows foreground-window focus check failed");
            return null;
        }
    }

    [DllImport("/usr/lib/libobjc.dylib")]
    private static extern IntPtr objc_getClass(string name);

    [DllImport("/usr/lib/libobjc.dylib")]
    private static extern IntPtr sel_registerName(string name);

    [DllImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend")]
    private static extern IntPtr objc_msgSend(IntPtr receiver, IntPtr selector);

    [DllImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool objc_msgSend_bool(IntPtr receiver, IntPtr selector);

    private static bool? IsMacAppActive()
    {
        try
        {
            var nsApp = objc_msgSend(objc_getClass("NSApplication"), sel_registerName("sharedApplication"));
            if (nsApp == IntPtr.Zero) return null;
            return objc_msgSend_bool(nsApp, sel_registerName("isActive"));
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "macOS NSApp.isActive focus check failed");
            return null;
        }
    }
}
