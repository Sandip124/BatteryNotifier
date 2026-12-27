using System.Globalization;
#if WINDOWS
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
#endif
using System.Text.RegularExpressions;
using BatteryNotifier.Core.Logger;
using BatteryNotifier.Core.Models;
using BatteryNotifier.Core.Utils;
using Serilog;

namespace BatteryNotifier.Core.Services;

public sealed class BatteryHealthService : IDisposable
{
    private static readonly Lazy<BatteryHealthService> LazyInstance = new(() => new BatteryHealthService());
    public static BatteryHealthService Instance => LazyInstance.Value;

    private static readonly ILogger Logger = BatteryNotifierAppLogger.ForContext("BatteryHealthService");
    private readonly Func<BatteryHealthInfo> _fetch;
    private readonly SemaphoreSlim _wake = new(0);
    private readonly CancellationTokenSource _cts = new();
    private bool _started;
    private bool _disposed;
    private volatile bool _activePolling;

    private static readonly TimeSpan BackgroundInterval = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan ActiveInterval = TimeSpan.FromSeconds(30);

    internal TimeSpan FirstRetry { get; init; } = TimeSpan.FromSeconds(10);

    public BatteryHealthInfo? LatestHealth { get; private set; }
    public event EventHandler<BatteryHealthInfo>? HealthUpdated;

    private BatteryHealthService() : this(FetchHealthInfo) { }

    internal BatteryHealthService(Func<BatteryHealthInfo> fetch) => _fetch = fetch;

    public void Start()
    {
        if (_started) return;
        _started = true;
        _ = Task.Run(() => RunPollingAsync(_cts.Token), _cts.Token);
    }

    public void SetActivePolling(bool active)
    {
        _activePolling = active;
        if (active) _wake.Release();
    }

    private async Task RunPollingAsync(CancellationToken ct)
    {
        try
        {
            // Windows: the battery driver can still be starting when the app opens at login.
            if (!TryRefresh())
            {
                await _wake.WaitAsync(FirstRetry, ct).ConfigureAwait(false);
                TryRefresh();
            }

            while (true)
            {
                await _wake.WaitAsync(_activePolling ? ActiveInterval : BackgroundInterval, ct).ConfigureAwait(false);
                TryRefresh();
            }
        }
        catch (OperationCanceledException ex)
        {
            Logger.Verbose(ex, "Health polling stopped");
        }
    }

    private bool TryRefresh()
    {
        try
        {
            return Refresh().HealthPercent.HasValue;
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Health check failed");
            return false;
        }
    }

    public BatteryHealthInfo Refresh()
    {
        var info = _fetch();
        DetectCannotSustainLoad(info);
        LatestHealth = info;
        HealthUpdated?.Invoke(this, info);
        return info;
    }

    private static void DetectCannotSustainLoad(BatteryHealthInfo info)
    {
        if (OperatingSystem.IsMacOS()) return;

        var store = Store.BatteryManagerStore.Instance;
        if (store.HasNoBattery || store.IsUnknown) return;
        if (info.HealthPercent.HasValue) return;
        if (store.IsPluggedIn) return;

        if (store.BatteryLifePercent > 10 && store.BatteryLifeRemaining == 0)
            info.CannotSustainLoad = true;
    }

    private static BatteryHealthInfo FetchHealthInfo()
    {
        if (OperatingSystem.IsMacOS())
            return FetchMacHealth();
        if (OperatingSystem.IsLinux())
            return FetchLinuxHealth();
#if WINDOWS
        if (OperatingSystem.IsWindows())
            return FetchWindowsHealth();
#endif
        return new BatteryHealthInfo();
    }

    private static BatteryHealthInfo FetchMacHealth()
    {
        var info = new BatteryHealthInfo();

        try
        {
            var output = ProcessRunner.Run("ioreg", "-r", "-c", "AppleSmartBattery");
            if (string.IsNullOrWhiteSpace(output)) return info;

            info.CycleCount = ParseInt(output, "\"CycleCount\"\\s*=\\s*(\\d+)");
            info.DesignCycleCount = ParseInt(output, "\"DesignCycleCount9C\"\\s*=\\s*(\\d+)");

            var tempRaw = ParseDouble(output, "\"Temperature\"\\s*=\\s*(\\d+)");
            if (tempRaw.HasValue)
                info.TemperatureCelsius = Math.Round(tempRaw.Value / 10.0 - 273.15, 1);

            info.VoltageVolts = ParseDouble(output, "\"Voltage\"\\s*=\\s*(\\d+)") / 1000.0;

            var timeMin = ParseInt(output, "\"TimeRemaining\"\\s*=\\s*(\\d+)");
            if (timeMin.HasValue && timeMin.Value != 65535)
                info.TimeRemainingSeconds = timeMin.Value * 60;
            
            var amperageRaw = ParseULong(output, "\"Amperage\"\\s*=\\s*(\\d+)");
            double? amperageMa = amperageRaw.HasValue ? (double)unchecked((long)amperageRaw.Value) : null;

            var rawMaxCap = ParseDouble(output, "\"AppleRawMaxCapacity\"\\s*=\\s*(\\d+)")
                         ?? ParseDouble(output, "\"FullChargeCapacity\"\\s*=\\s*(\\d+)");
            var designCap = ParseDouble(output, "\"DesignCapacity\"\\s*=\\s*(\\d+)");

            if (rawMaxCap.HasValue && designCap.HasValue && designCap.Value > 0)
            {
                info.HealthPercent = Math.Round(rawMaxCap.Value / designCap.Value * 100, 1);
            }

            if (amperageMa.HasValue && info.VoltageVolts.HasValue)
            {
                info.PowerRateWatts = Math.Round(
                    Math.Abs(amperageMa.Value) * info.VoltageVolts.Value / 1000.0, 2);
            }

            var permanentFailure = ParseInt(output, "\"PermanentFailureStatus\"\\s*=\\s*(\\d+)");
            if (permanentFailure is > 0)
                info.CannotSustainLoad = true;
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Failed to parse macOS battery health");
        }

        return info;
    }

#if WINDOWS

    private static readonly Guid GUID_DEVINTERFACE_BATTERY =
        new("72631e54-78a4-11d0-bcf7-00aa00b7b32a");

    private const uint IOCTL_BATTERY_QUERY_TAG = 0x00294040;
    private const uint IOCTL_BATTERY_QUERY_INFORMATION = 0x00294044;
    private const uint IOCTL_BATTERY_QUERY_STATUS = 0x0029404C;

    private const uint DIGCF_PRESENT = 0x02;
    private const uint DIGCF_DEVICEINTERFACE = 0x10;
    private const int INVALID_HANDLE_VALUE = -1;

    private enum QueryInformationLevel
    {
        BatteryInformation = 0,
        BatteryTemperature = 2,
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BatteryInformation
    {
        public uint Capabilities;
        public byte Technology;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 3)]
        public byte[] Reserved;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
        public byte[] Chemistry;
        public uint DesignedCapacity;      
        public uint FullChargedCapacity;   
        public uint DefaultAlert1;
        public uint DefaultAlert2;
        public uint CriticalBias;
        public uint CycleCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct QueryInformation
    {
        public uint BatteryTag;
        public QueryInformationLevel InformationLevel;
        public uint AtRate;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaitStatus
    {
        public uint BatteryTag;
        public uint Timeout;
        public uint PowerState;
        public uint LowCapacity;
        public uint HighCapacity;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeBatteryStatus
    {
        public uint PowerState;
        public uint Capacity;     
        public uint Voltage;      
        public int Rate;          
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInterfaceData
    {
        public uint cbSize;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public IntPtr Reserved;
    }

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevs(
        ref Guid classGuid, IntPtr enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiEnumDeviceInterfaces(
        IntPtr deviceInfoSet, IntPtr deviceInfoData, ref Guid interfaceClassGuid,
        uint memberIndex, ref DeviceInterfaceData deviceInterfaceData);

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Auto)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceInterfaceDetail(
        IntPtr deviceInfoSet, ref DeviceInterfaceData deviceInterfaceData,
        IntPtr deviceInterfaceDetailData, uint deviceInterfaceDetailDataSize,
        out uint requiredSize, IntPtr deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern IntPtr CreateFile(
        string lpFileName, uint dwDesiredAccess, uint dwShareMode,
        IntPtr lpSecurityAttributes, uint dwCreationDisposition,
        uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        IntPtr hDevice, uint dwIoControlCode,
        ref uint lpInBuffer, uint nInBufferSize,
        out uint lpOutBuffer, uint nOutBufferSize,
        out uint lpBytesReturned, IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        IntPtr hDevice, uint dwIoControlCode,
        ref QueryInformation lpInBuffer, uint nInBufferSize,
        out BatteryInformation lpOutBuffer, uint nOutBufferSize,
        out uint lpBytesReturned, IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        IntPtr hDevice, uint dwIoControlCode,
        ref QueryInformation lpInBuffer, uint nInBufferSize,
        out uint lpOutBuffer, uint nOutBufferSize,
        out uint lpBytesReturned, IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        IntPtr hDevice, uint dwIoControlCode,
        ref WaitStatus lpInBuffer, uint nInBufferSize,
        out NativeBatteryStatus lpOutBuffer, uint nOutBufferSize,
        out uint lpBytesReturned, IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    [SupportedOSPlatform("windows")]
    private static BatteryHealthInfo FetchWindowsHealth()
    {
        var info = new BatteryHealthInfo();

        try
        {
            FetchViaIoctl(info);
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "IOCTL battery query failed, trying WMI fallback");
            try { FetchViaWmi(info); }
            catch (Exception wmiEx) { Logger.Warning(wmiEx, "WMI battery query also failed"); }
        }

        return info;
    }

    private static void FetchViaIoctl(BatteryHealthInfo info)
    {
        var guid = GUID_DEVINTERFACE_BATTERY;
        var hDevInfo = SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero,
            DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);

        if (hDevInfo == new IntPtr(INVALID_HANDLE_VALUE))
            throw new InvalidOperationException("SetupDiGetClassDevs failed");

        try
        {
            var diData = new DeviceInterfaceData
            {
                cbSize = (uint)Marshal.SizeOf<DeviceInterfaceData>()
            };

            if (!SetupDiEnumDeviceInterfaces(hDevInfo, IntPtr.Zero, ref guid, 0, ref diData))
                throw new InvalidOperationException("No battery device found");

            var devicePath = GetDevicePath(hDevInfo, ref diData);
            if (devicePath == null)
                throw new InvalidOperationException("Failed to get battery device path");

            const uint GENERIC_READ = 0x80000000;
            const uint GENERIC_WRITE = 0x40000000;
            const uint FILE_SHARE_READ_WRITE = 0x03;
            const uint OPEN_EXISTING = 3;

            var hBattery = CreateFile(devicePath, GENERIC_READ | GENERIC_WRITE,
                FILE_SHARE_READ_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);

            if (hBattery == new IntPtr(INVALID_HANDLE_VALUE))
                throw new InvalidOperationException("Failed to open battery device");

            try
            {
                uint waitTimeout = 0;
                if (!DeviceIoControl(hBattery, IOCTL_BATTERY_QUERY_TAG,
                        ref waitTimeout, sizeof(uint),
                        out uint batteryTag, sizeof(uint),
                        out _, IntPtr.Zero) || batteryTag == 0)
                    throw new InvalidOperationException("Failed to get battery tag");

                QueryBatteryInformation(hBattery, batteryTag, info);

                QueryBatteryStatus(hBattery, batteryTag, info);

                QueryBatteryTemperature(hBattery, batteryTag, info);
            }
            finally
            {
                CloseHandle(hBattery);
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(hDevInfo);
        }
    }

    private static void QueryBatteryInformation(IntPtr hBattery, uint batteryTag, BatteryHealthInfo info)
    {
        var query = new QueryInformation
        {
            BatteryTag = batteryTag,
            InformationLevel = QueryInformationLevel.BatteryInformation
        };

        if (!DeviceIoControl(hBattery, IOCTL_BATTERY_QUERY_INFORMATION,
                ref query, (uint)Marshal.SizeOf(query),
                out BatteryInformation batInfo, (uint)Marshal.SizeOf<BatteryInformation>(),
                out _, IntPtr.Zero))
            return;

        Logger.Debug("IOCTL BatteryInformation: DesignCap={Design}, FullCap={Full}, Cycles={Cycles}",
            batInfo.DesignedCapacity, batInfo.FullChargedCapacity, batInfo.CycleCount);

        if (batInfo.DesignedCapacity > 0 && batInfo.FullChargedCapacity > 0)
            info.HealthPercent = Math.Round((double)batInfo.FullChargedCapacity / batInfo.DesignedCapacity * 100, 1);

        if (batInfo.CycleCount > 0)
            info.CycleCount = (int)batInfo.CycleCount;
    }

    private static void QueryBatteryStatus(IntPtr hBattery, uint batteryTag, BatteryHealthInfo info)
    {
        var waitStatus = new WaitStatus { BatteryTag = batteryTag };

        if (!DeviceIoControl(hBattery, IOCTL_BATTERY_QUERY_STATUS,
                ref waitStatus, (uint)Marshal.SizeOf(waitStatus),
                out NativeBatteryStatus status, (uint)Marshal.SizeOf<NativeBatteryStatus>(),
                out _, IntPtr.Zero))
            return;

        Logger.Debug("IOCTL BatteryStatus: Voltage={Voltage}mV, Rate={Rate}mW, Capacity={Cap}mWh",
            status.Voltage, status.Rate, status.Capacity);

        if (status.Voltage > 0)
            info.VoltageVolts = status.Voltage / 1000.0;

        if (status.Rate != 0)
            info.PowerRateWatts = Math.Round(Math.Abs(status.Rate) / 1000.0, 2);
    }

    private static void QueryBatteryTemperature(IntPtr hBattery, uint batteryTag, BatteryHealthInfo info)
    {
        var query = new QueryInformation
        {
            BatteryTag = batteryTag,
            InformationLevel = QueryInformationLevel.BatteryTemperature
        };

        if (DeviceIoControl(hBattery, IOCTL_BATTERY_QUERY_INFORMATION,
                ref query, (uint)Marshal.SizeOf(query),
                out uint tempDecikelvin, sizeof(uint),
                out _, IntPtr.Zero) && tempDecikelvin > 0)
        {
            info.TemperatureCelsius = Math.Round((tempDecikelvin / 10.0) - 273.15, 1);
        }
    }

    private static string? GetDevicePath(IntPtr hDevInfo, ref DeviceInterfaceData diData)
    {
        SetupDiGetDeviceInterfaceDetail(hDevInfo, ref diData, IntPtr.Zero, 0,
            out uint requiredSize, IntPtr.Zero);

        if (requiredSize == 0) return null;

        var detailDataPtr = Marshal.AllocHGlobal((int)requiredSize);
        try
        {
            Marshal.WriteInt32(detailDataPtr, IntPtr.Size == 8 ? 8 : 5);

            if (!SetupDiGetDeviceInterfaceDetail(hDevInfo, ref diData, detailDataPtr,
                    requiredSize, out _, IntPtr.Zero))
                return null;

            return Marshal.PtrToStringAuto(detailDataPtr + 4);
        }
        finally
        {
            Marshal.FreeHGlobal(detailDataPtr);
        }
    }

    // Windows: some battery drivers reject the IOCTL.
    [SupportedOSPlatform("windows")]
    private static void FetchViaWmi(BatteryHealthInfo info)
    {
        var designCap = ReadWmi("DesignedCapacity", "BatteryStaticData") ?? 0;
        var fullCap = ReadWmi("FullChargedCapacity", "BatteryFullChargedCapacity") ?? 0;

        if (designCap > 0 && fullCap > 0 && !info.HealthPercent.HasValue)
            info.HealthPercent = Math.Round((double)fullCap / designCap * 100, 1);

        info.CycleCount ??= (int?)ReadWmi("CycleCount", "BatteryCycleCount");
    }

    [SupportedOSPlatform("windows")]
    private static long? ReadWmi(string property, string wmiClass)
    {
        using var searcher = new System.Management.ManagementObjectSearcher("root\\WMI", $"SELECT {property} FROM {wmiClass}");
        using var rows = searcher.Get();
        return rows.Cast<System.Management.ManagementBaseObject>()
            .Select(row => (long?)Convert.ToInt64(row[property]))
            .FirstOrDefault();
    }
#endif

    private static BatteryHealthInfo FetchLinuxHealth()
    {
        var info = new BatteryHealthInfo();

        try
        {
            var batDir = FindLinuxBatteryDirectory();
            if (batDir == null) return info;

            var energyFull = ReadSysfsLong(batDir, "energy_full") ?? ReadSysfsLong(batDir, "charge_full");
            var energyDesign = ReadSysfsLong(batDir, "energy_full_design") ?? ReadSysfsLong(batDir, "charge_full_design");
            if (energyFull.HasValue && energyDesign is > 0)
                info.HealthPercent = Math.Round((double)energyFull.Value / energyDesign.Value * 100, 1);

            var cycleCount = ReadSysfsLong(batDir, "cycle_count");
            if (cycleCount is > 0)
                info.CycleCount = (int)cycleCount.Value;

            var temp = ReadSysfsLong(batDir, "temp");
            if (temp.HasValue)
                info.TemperatureCelsius = temp.Value / 10.0;

            var voltageNow = ReadSysfsLong(batDir, "voltage_now");
            if (voltageNow.HasValue)
                info.VoltageVolts = voltageNow.Value / 1_000_000.0;

            info.PowerRateWatts = ReadLinuxPowerRateWatts(batDir, voltageNow);
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Failed to parse Linux battery health");
        }

        return info;
    }

    private static double? ReadLinuxPowerRateWatts(string batDir, long? voltageNow)
    {
        var powerNow = ReadSysfsLong(batDir, "power_now");
        if (powerNow.HasValue)
            return Math.Round(Math.Abs(powerNow.Value) / 1_000_000.0, 2);

        var currentNow = ReadSysfsLong(batDir, "current_now");
        return currentNow.HasValue && voltageNow.HasValue
            ? Math.Round(Math.Abs(currentNow.Value) * voltageNow.Value / 1e12, 2)
            : null;
    }

    private static string? FindLinuxBatteryDirectory()
    {
        const string BasePath = "/sys/class/power_supply";
        if (!Directory.Exists(BasePath)) return null;

        return Directory.GetDirectories(BasePath).FirstOrDefault(IsBatteryDirectory);
    }

    private static bool IsBatteryDirectory(string dir) =>
        Path.GetFileName(dir).StartsWith("BAT", StringComparison.OrdinalIgnoreCase) &&
        ReadSysfsText(Path.Combine(dir, "type")) is { } type &&
        type.Equals("Battery", StringComparison.OrdinalIgnoreCase);

    private static string? ReadSysfsText(string path) =>
        File.Exists(path) ? File.ReadAllText(path).Trim() : null;

    private static long? ReadSysfsLong(string batDir, string fileName) =>
        ReadSysfsLong(Path.Combine(batDir, fileName));

    private static long? ReadSysfsLong(string path) =>
        ReadSysfsText(path) is { } text &&
        long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var val)
            ? val
            : null;

    private static int? ParseInt(string text, string pattern)
    {
        var m = Regex.Match(text, pattern, RegexOptions.None, TimeSpan.FromSeconds(1));
        return m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    private static double? ParseDouble(string text, string pattern)
    {
        var m = Regex.Match(text, pattern, RegexOptions.None, TimeSpan.FromSeconds(1));
        return m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    private static ulong? ParseULong(string text, string pattern)
    {
        var m = Regex.Match(text, pattern, RegexOptions.None, TimeSpan.FromSeconds(1));
        return m.Success && ulong.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cts.Cancel();
        _cts.Dispose();
        _wake.Dispose();
        HealthUpdated = null;
    }
}
