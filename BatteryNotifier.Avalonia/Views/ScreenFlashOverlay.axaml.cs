using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using BatteryNotifier.Core.Logger;
using BatteryNotifier.Core.Models;

namespace BatteryNotifier.Avalonia.Views;

/// <summary>
/// Click-through window that glows along the screen edges. One timer drives it: each frame computes
/// the glow from the time since the flash began, so it stays in step with the sound.
/// </summary>
public partial class ScreenFlashOverlay : Window
{
    // The envelope has 20 samples a second and the glow is a soft gradient, so 30 frames are enough.
    private static readonly TimeSpan FrameInterval = TimeSpan.FromMilliseconds(33);
    private const int StopFadeOutMs = 250;

    private const double PeakOpacity = 0.4;
    // Intensity also drives the glow's band height: quiet → thin, loud → tall.
    private const double MinGlowThickness = 12;
    private const double MaxGlowThickness = 95;
    private const double DefaultGlowThickness = 60;
    // Approximate gap between sound-loop iterations (the player starts again each time).
    private const int LoopGapMs = 940;

    private const int PulseFadeInMs = 400;
    private const int PulseHoldMs = 500;
    private const int PulseFadeOutMs = 600;
    private const int PulseMs = PulseFadeInMs + PulseHoldMs + PulseFadeOutMs + 250;

    // CGWindowLevel constants (from CGWindowLevel.h)
    private const int NsWindowLevelScreenSaver = 1000;      // kCGScreenSaverWindowLevel
    internal const int NsWindowLevelAboveScreenSaver = 1001;  // screenSaver + 1 (for NotificationCard)

    private readonly DispatcherTimer _frames;
    private readonly Stopwatch _clock = new();
    private FlashSequence? _sequence;
    private int _durationMs;
    private double? _fadeFrom; // opacity when the closing fade began, null while the flash plays

    public ScreenFlashOverlay()
    {
        InitializeComponent();
        _frames = new DispatcherTimer(FrameInterval, DispatcherPriority.Render, (_, _) => DrawFrame());
        _frames.Stop(); // this constructor starts the timer
    }

    /// <summary>Glows along the sound's envelope, or pulses steadily when there is none.</summary>
    public void Flash(Color color, int durationMs, FlashSequence? sequence)
    {
        GlowControl.GlowColor = color;
        _sequence = sequence is { Intensities.Count: > 1 } ? sequence : null;
        _durationMs = _sequence != null ? durationMs : Math.Max(1, durationMs / PulseMs) * PulseMs;
        _fadeFrom = null;
        _clock.Restart();
        _frames.Start();
    }

    /// <summary>Fades out and hides; the window stays alive for the next flash.</summary>
    public void StopFlash()
    {
        if (!_frames.IsEnabled || _fadeFrom != null) return;
        _fadeFrom = GlowControl.GlowOpacity;
        _clock.Restart();
    }

    private void DrawFrame()
    {
        if (_fadeFrom == null && _clock.ElapsedMilliseconds >= _durationMs)
            StopFlash();

        var ms = _clock.Elapsed.TotalMilliseconds;
        if (_fadeFrom is { } from)
        {
            if (ms >= StopFadeOutMs)
            {
                _frames.Stop();
                GlowControl.Draw(0, GlowControl.GlowThickness);
                Hide();
                return;
            }
            GlowControl.Draw(from * (1 - ms / StopFadeOutMs), GlowControl.GlowThickness);
        }
        else if (_sequence != null)
        {
            var intensity = _sequence.IntensityAt(ms, _sequence.DurationMs < _durationMs ? LoopGapMs : 0);
            GlowControl.Draw(intensity * PeakOpacity,
                MinGlowThickness + intensity * (MaxGlowThickness - MinGlowThickness));
        }
        else
        {
            GlowControl.Draw(PulseAt(ms % PulseMs) * PeakOpacity, DefaultGlowThickness);
        }
    }

    private static double PulseAt(double ms) => ms switch
    {
        < PulseFadeInMs => ms / PulseFadeInMs,
        < PulseFadeInMs + PulseHoldMs => 1,
        _ => Math.Max(0, 1 - (ms - PulseFadeInMs - PulseHoldMs) / PulseFadeOutMs),
    };

    protected override void OnClosed(EventArgs e)
    {
        _frames.Stop();
        base.OnClosed(e);
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);

        try
        {
            if (OperatingSystem.IsMacOS())
                ConfigureMacOverlay();
            else if (OperatingSystem.IsWindows())
                ConfigureWindowsOverlay();
            else if (OperatingSystem.IsLinux())
                ConfigureLinuxOverlay();
        }
        catch (DllNotFoundException ex)
        {
            BatteryNotifierAppLogger.ForContext<ScreenFlashOverlay>()
                .Debug(ex, "Native overlay configuration unavailable — click-through disabled");
        }
    }

    // ── macOS: overlay above menu bar, Dock, and fullscreen apps ──

    [DllImport("/usr/lib/libobjc.dylib")]
    private static extern IntPtr objc_getClass(string className);

    [DllImport("/usr/lib/libobjc.dylib")]
    private static extern IntPtr sel_registerName(string selector);

    [DllImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend")]
    private static extern IntPtr objc_msgSend(IntPtr receiver, IntPtr selector);

    [DllImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend")]
    private static extern void objc_msgSend_IntPtr(IntPtr receiver, IntPtr selector, IntPtr arg);

    [DllImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend")]
    private static extern void objc_msgSend_Bool(IntPtr receiver, IntPtr selector, bool arg);

    [StructLayout(LayoutKind.Sequential)]
    private struct NSRect { public double X, Y, Width, Height; }

    // ARM64 returns structs in registers; x86_64 uses objc_msgSend_stret
    [DllImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend")]
    private static extern NSRect objc_msgSend_NSRect(IntPtr receiver, IntPtr selector);

    [DllImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend_stret")]
    private static extern void objc_msgSend_stret_NSRect(out NSRect result, IntPtr receiver, IntPtr selector);

    [DllImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend")]
    private static extern void objc_msgSend_NSRect_Bool(IntPtr receiver, IntPtr selector, NSRect frame, bool display);

    private void ConfigureMacOverlay()
    {
        var nsWindow = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (nsWindow == IntPtr.Zero) return;

        // Window level 1000 — above Dock (20), menu bar (24), popups (101)
        objc_msgSend_IntPtr(nsWindow, sel_registerName("setLevel:"),
            NsWindowLevelScreenSaver);

        // Click-through
        objc_msgSend_Bool(nsWindow, sel_registerName("setIgnoresMouseEvents:"), true);

        // canJoinAllSpaces | stationary | ignoresCycle | fullScreenAuxiliary
        const long collectionBehavior = (1 << 0) | (1 << 4) | (1 << 6) | (1 << 8);
        objc_msgSend_IntPtr(nsWindow, sel_registerName("setCollectionBehavior:"),
            unchecked((IntPtr)collectionBehavior)); // small bitmask — cannot overflow

        // Exclude from screen capture (sharingType = .none = 0)
        objc_msgSend_IntPtr(nsWindow, sel_registerName("setSharingType:"), IntPtr.Zero);

        // Expand frame to full screen (including menu bar + Dock area).
        // macOS constrainFrameRect otherwise clips to visibleFrame.
        SetFrameToFullScreen(nsWindow);
    }

    private static void SetFrameToFullScreen(IntPtr nsWindow)
    {
        var mainScreen = objc_msgSend(objc_getClass("NSScreen"), sel_registerName("mainScreen"));
        if (mainScreen == IntPtr.Zero) return;

        var frameSel = sel_registerName("frame");
        var screenFrame = RuntimeInformation.ProcessArchitecture == Architecture.Arm64
            ? objc_msgSend_NSRect(mainScreen, frameSel)
            : GetNSRect_x64(mainScreen, frameSel);

        objc_msgSend_NSRect_Bool(nsWindow, sel_registerName("setFrame:display:"), screenFrame, true);
    }

    private static NSRect GetNSRect_x64(IntPtr receiver, IntPtr selector)
    {
        objc_msgSend_stret_NSRect(out var rect, receiver, selector);
        return rect;
    }

    // ── Windows: click-through via extended window style ──

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);

    private void ConfigureWindowsOverlay()
    {
        var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (handle == IntPtr.Zero) return;

        const int GWL_EXSTYLE = -20;
        const int WS_EX_TRANSPARENT = 0x20;
        const int WS_EX_LAYERED = 0x80000;

        int style = GetWindowLong(handle, GWL_EXSTYLE);
        SetWindowLong(handle, GWL_EXSTYLE, style | WS_EX_LAYERED | WS_EX_TRANSPARENT);

        // Exclude from screen capture (WDA_EXCLUDEFROMCAPTURE = 0x11)
        SetWindowDisplayAffinity(handle, 0x11);
    }

    // ── Linux: click-through via X11 XShape extension ──

    [DllImport("libX11.so.6")]
    private static extern IntPtr XOpenDisplay(IntPtr display);

    [DllImport("libX11.so.6")]
    private static extern int XCloseDisplay(IntPtr display);

    [DllImport("libXext.so.6")]
    private static extern void XShapeCombineRectangles(
        IntPtr display, IntPtr window, int destKind, int xOff, int yOff,
        IntPtr rectangles, int nRects, int op, int ordering);

    private const int ShapeInput = 2;   // ShapeInput — input region (click-through)
    private const int ShapeSet = 0;     // ShapeSet — replace region

    private void ConfigureLinuxOverlay()
    {
        var log = BatteryNotifierAppLogger.ForContext<ScreenFlashOverlay>();
        var xWindow = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        var wayland = Environment.GetEnvironmentVariable("WAYLAND_DISPLAY");

        if (xWindow == IntPtr.Zero)
        {
            log.Warning("Linux overlay: no X11 window handle (Wayland={Wayland}) — click-through not applied; glow may not size/show correctly",
                wayland);
            return;
        }

        var display = XOpenDisplay(IntPtr.Zero);
        if (display == IntPtr.Zero)
        {
            log.Warning("Linux overlay: XOpenDisplay failed (Wayland={Wayland}) — no XShape click-through", wayland);
            return;
        }

        try
        {
            // Set an empty input shape — all mouse events pass through
            XShapeCombineRectangles(display, xWindow, ShapeInput,
                0, 0, IntPtr.Zero, 0, ShapeSet, 0);
            log.Information("Linux overlay: XShape click-through applied at {Width}x{Height} pos {Pos} (Wayland={Wayland})",
                Width, Height, Position, wayland);
        }
        finally
        {
            XCloseDisplay(display);
        }
    }
}