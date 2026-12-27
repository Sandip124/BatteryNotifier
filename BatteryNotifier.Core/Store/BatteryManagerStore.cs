namespace BatteryNotifier.Core.Store;

public sealed class BatteryManagerStore
{
    private static readonly Lazy<BatteryManagerStore> LazyInstance = new(() => new BatteryManagerStore());
    public static BatteryManagerStore Instance => LazyInstance.Value;

    private readonly Lock _lock = new();

    private BatteryManagerStore() { }

    // .NET: volatile is not allowed on double, so that field uses Interlocked.
    private volatile int _batteryLifeRemaining;
    private double _batteryLifePercent;
    private volatile bool _isCharging;
    private volatile bool _isPluggedIn;
    private volatile bool _hasNoBattery;
    private volatile bool _isUnknown;

    public int BatteryLifeRemaining => _batteryLifeRemaining;
    public TimeSpan BatteryLifeRemainingInSeconds => TimeSpan.FromSeconds(_batteryLifeRemaining);
    public double BatteryLifePercent => Interlocked.CompareExchange(ref _batteryLifePercent, 0, 0);

    public bool IsCharging => _isCharging;
    public bool IsPluggedIn => _isPluggedIn;
    public bool HasNoBattery => _hasNoBattery;
    public bool IsUnknown => _isUnknown;

    public void SetChargingState(bool isCharging, bool isPluggedIn)
    {
        lock (_lock)
        {
            _isCharging = isCharging;
            _isPluggedIn = isPluggedIn;
        }
    }

    public void SetHasNoBattery(bool hasNoBattery) => _hasNoBattery = hasNoBattery;
    public void SetIsUnknown(bool isUnknown) => _isUnknown = isUnknown;
    public void SetBatteryLife(int batteryLife) => _batteryLifeRemaining = batteryLife;

    public void SetBatteryLifePercentage(double currentStatusBatteryLifePercent)
    {
        Interlocked.Exchange(ref _batteryLifePercent, currentStatusBatteryLifePercent);
    }
}
