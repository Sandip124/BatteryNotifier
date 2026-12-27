using System.Runtime.InteropServices;
using BatteryNotifier.Core.Logger;
using Serilog;

namespace BatteryNotifier.Core.Services;

// macOS: App Nap lowers the priority by itself.
public static class EfficiencyModeService
{
    private static readonly ILogger Logger = BatteryNotifierAppLogger.ForContext("EfficiencyModeService");

    private static readonly Lock Gate = new();
    private static bool _windowVisible = true;
    private static bool _notificationVisible;
    private static bool _isEfficient;

    public static void SetWindowVisible(bool visible)
    {
        lock (Gate)
        {
            _windowVisible = visible;
            Update();
        }
    }

    public static void SetNotificationVisible(bool visible)
    {
        lock (Gate)
        {
            _notificationVisible = visible;
            Update();
        }
    }

    private static void Update()
    {
        var efficient = !_windowVisible && !_notificationVisible;
        if (efficient == _isEfficient) return;
        _isEfficient = efficient;

        if (OperatingSystem.IsWindows())
            SetWindowsEcoQoS(efficient);
        else if (OperatingSystem.IsLinux())
            SetLinuxNice(efficient);

        Logger.Debug("Efficiency mode: {Enabled}", efficient);
    }

#if WINDOWS
    private const int ProcessPowerThrottling = 4;
    private const uint PROCESS_POWER_THROTTLING_CURRENT_VERSION = 1;
    private const uint PROCESS_POWER_THROTTLING_EXECUTION_SPEED = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_POWER_THROTTLING_STATE
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessInformation(
        IntPtr hProcess, int ProcessInformationClass,
        ref PROCESS_POWER_THROTTLING_STATE processInformation,
        uint processInformationSize);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();
#endif

    private static void SetWindowsEcoQoS(bool enable)
    {
#if WINDOWS
        try
        {
            var state = new PROCESS_POWER_THROTTLING_STATE
            {
                Version = PROCESS_POWER_THROTTLING_CURRENT_VERSION,
                ControlMask = PROCESS_POWER_THROTTLING_EXECUTION_SPEED,
                StateMask = enable ? PROCESS_POWER_THROTTLING_EXECUTION_SPEED : 0
            };

            SetProcessInformation(GetCurrentProcess(), ProcessPowerThrottling,
                ref state, (uint)Marshal.SizeOf(state));
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "Failed to set Windows EcoQoS");
        }
#endif
    }

    // Linux: without privileges a process can raise its nice value but never lower it again.

    [DllImport("libc", EntryPoint = "setpriority")]
    private static extern int setpriority(int which, int who, int prio);

    private const int PRIO_PROCESS = 0;
    private const int NiceEfficient = 10;

    private static void SetLinuxNice(bool enable)
    {
        if (!enable) return;

        try
        {
            var result = setpriority(PRIO_PROCESS, 0, NiceEfficient);
            if (result != 0)
                Logger.Debug("setpriority returned {Result} — nice value may not have changed", result);
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Failed to set Linux nice value");
        }
    }
}
