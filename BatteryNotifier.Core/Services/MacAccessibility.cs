using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace BatteryNotifier.Core.Services;

/// <summary>
/// In-process macOS Accessibility queries for Focus and fullscreen state. All of them need the
/// Accessibility permission; without it they report "unknown" or false.
/// </summary>
[SupportedOSPlatform("macos")]
internal static class MacAccessibility
{
    // The process that draws the system menu bar items: MenuBarAgent on macOS 27, ControlCenter before.
    private static readonly string[] MenuBarOwners = ["com.apple.MenuBarAgent", "com.apple.controlcenter"];

    // MenuBarAgent wraps each item in a group, so items sit one level below the menu bar.
    private const int MenuBarItemDepth = 2;

    private const float MessagingTimeoutSeconds = 0.5f;

    /// <summary>
    /// True when the menu bar shows the Focus item, which macOS adds while a Focus is on.
    /// Null when no menu bar could be read.
    /// </summary>
    internal static bool? IsFocusShownInMenuBar() => InAutoreleasePool<bool?>(() =>
    {
        bool? result = null;
        foreach (var bundleId in MenuBarOwners)
        {
            var app = CreateApplicationElement(bundleId);
            if (app == 0) continue;

            var menuBar = CopyAttribute(app, "AXExtrasMenuBar");
            if (menuBar != 0)
            {
                result = result == true || ContainsFocusItem(menuBar, MenuBarItemDepth);
                CFRelease(menuBar);
            }
            CFRelease(app);
        }
        return result;
    });

    /// <summary>True when the focused window is in native fullscreen or covers the main display.</summary>
    internal static bool IsFocusedWindowFullscreen()
    {
        var system = AXUIElementCreateSystemWide();
        AXUIElementSetMessagingTimeout(system, MessagingTimeoutSeconds);
        var app = CopyAttribute(system, "AXFocusedApplication");
        var window = app == 0 ? 0 : CopyAttribute(app, "AXFocusedWindow");
        try
        {
            return window != 0 && (IsTrue(window, "AXFullScreen") || CoversMainDisplay(window));
        }
        finally
        {
            Release(window);
            Release(app);
            CFRelease(system);
        }
    }

    private static bool ContainsFocusItem(nint element, int depth)
    {
        if (CopyString(element, "AXDescription") == "Focus"
            || CopyString(element, "AXIdentifier")?.Contains("menuextra.focus", StringComparison.Ordinal) == true)
            return true;
        if (depth == 0) return false;

        var children = CopyAttribute(element, "AXChildren");
        if (children == 0) return false;

        var found = false;
        for (nint i = 0, count = CFArrayGetCount(children); i < count && !found; i++)
            found = ContainsFocusItem(CFArrayGetValueAtIndex(children, i), depth - 1);

        CFRelease(children);
        return found;
    }

    private static bool CoversMainDisplay(nint window)
    {
        var position = CopyAttribute(window, "AXPosition");
        var size = CopyAttribute(window, "AXSize");
        var display = CGDisplayBounds(CGMainDisplayID());

        var covers = position != 0 && size != 0
            && AXValueGetValue(position, AXValueCGPoint, out var origin) && origin is { X: 0, Y: <= 0 }
            && AXValueGetValue(size, AXValueCGSize, out var extent)
            && extent.X >= display.Width && extent.Y >= display.Height;

        Release(position);
        Release(size);
        return covers;
    }

    private static bool IsTrue(nint element, string attribute)
    {
        var value = CopyAttribute(element, attribute);
        if (value == 0) return false;
        var result = CFGetTypeID(value) == CFBooleanGetTypeID() && CFBooleanGetValue(value);
        CFRelease(value);
        return result;
    }

    private static string? CopyString(nint element, string attribute)
    {
        var value = CopyAttribute(element, attribute);
        if (value == 0) return null;

        string? result = null;
        if (CFGetTypeID(value) == CFStringGetTypeID())
        {
            var buffer = new byte[256];
            if (CFStringGetCString(value, buffer, buffer.Length, Utf8))
                result = Marshal.PtrToStringUTF8(Marshal.UnsafeAddrOfPinnedArrayElement(buffer, 0));
        }
        CFRelease(value);
        return result;
    }

    /// <summary>Returns an owned reference the caller releases, or 0.</summary>
    private static nint CopyAttribute(nint element, string attribute)
    {
        var name = CFStringCreateWithCString(0, attribute, Utf8);
        var status = AXUIElementCopyAttributeValue(element, name, out var value);
        CFRelease(name);
        return status == 0 ? value : 0;
    }

    private static nint CreateApplicationElement(string bundleId)
    {
        var name = CFStringCreateWithCString(0, bundleId, Utf8);
        var apps = objc_msgSend(objc_getClass("NSRunningApplication"),
            sel_registerName("runningApplicationsWithBundleIdentifier:"), name);
        CFRelease(name);

        var app = objc_msgSend(apps, sel_registerName("firstObject"));
        if (app == 0) return 0;

        var element = AXUIElementCreateApplication(objc_msgSend_int(app, sel_registerName("processIdentifier")));
        AXUIElementSetMessagingTimeout(element, MessagingTimeoutSeconds);
        return element;
    }

    private static T InAutoreleasePool<T>(Func<T> body)
    {
        var pool = objc_autoreleasePoolPush();
        try { return body(); }
        finally { objc_autoreleasePoolPop(pool); }
    }

    private static void Release(nint value)
    {
        if (value != 0) CFRelease(value);
    }

    private const string ApplicationServices =
        "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices";
    private const string CoreFoundation =
        "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const string ObjC = "/usr/lib/libobjc.dylib";
    private const uint Utf8 = 0x08000100;
    private const int AXValueCGPoint = 1;
    private const int AXValueCGSize = 2;

    // Stands in for both CGPoint and CGSize, which are two doubles each.
    [StructLayout(LayoutKind.Sequential)]
    private struct CGPair { public double X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct CGRect { public double X, Y, Width, Height; }

    [DllImport(ApplicationServices)] private static extern nint AXUIElementCreateSystemWide();
    [DllImport(ApplicationServices)] private static extern nint AXUIElementCreateApplication(int pid);
    [DllImport(ApplicationServices)] private static extern int AXUIElementSetMessagingTimeout(nint element, float seconds);
    [DllImport(ApplicationServices)] private static extern int AXUIElementCopyAttributeValue(nint element, nint attribute, out nint value);
    [DllImport(ApplicationServices)] [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool AXValueGetValue(nint value, int type, out CGPair result);
    [DllImport(ApplicationServices)] private static extern uint CGMainDisplayID();
    [DllImport(ApplicationServices)] private static extern CGRect CGDisplayBounds(uint display);

    [DllImport(CoreFoundation)] private static extern void CFRelease(nint value);
    [DllImport(CoreFoundation)] private static extern nint CFGetTypeID(nint value);
    [DllImport(CoreFoundation)] private static extern nint CFStringGetTypeID();
    [DllImport(CoreFoundation)] private static extern nint CFBooleanGetTypeID();
    [DllImport(CoreFoundation)] [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool CFBooleanGetValue(nint value);
    [DllImport(CoreFoundation)] private static extern nint CFArrayGetCount(nint array);
    [DllImport(CoreFoundation)] private static extern nint CFArrayGetValueAtIndex(nint array, nint index);
    [DllImport(CoreFoundation)] private static extern nint CFStringCreateWithCString(
        nint allocator, [MarshalAs(UnmanagedType.LPUTF8Str)] string value, uint encoding);
    [DllImport(CoreFoundation)] [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool CFStringGetCString(nint value, byte[] buffer, nint size, uint encoding);

    [DllImport(ObjC)] private static extern nint objc_getClass([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(ObjC)] private static extern nint sel_registerName([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(ObjC)] private static extern nint objc_msgSend(nint receiver, nint selector);
    [DllImport(ObjC)] private static extern nint objc_msgSend(nint receiver, nint selector, nint argument);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern int objc_msgSend_int(nint receiver, nint selector);
    [DllImport(ObjC)] private static extern nint objc_autoreleasePoolPush();
    [DllImport(ObjC)] private static extern void objc_autoreleasePoolPop(nint pool);
}
