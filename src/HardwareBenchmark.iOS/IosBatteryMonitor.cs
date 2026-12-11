using Foundation;
using UIKit;

namespace HardwareBenchmark.iOS;

/// <summary>
/// Battery level and state from <see cref="UIDevice"/>. UIKit is only used on the main thread: monitoring is enabled
/// when the monitor is created (at launch, on the main thread) and the values are refreshed by UIKit's change
/// notifications, which arrive on the main thread. Any thread can read the cached values.
/// </summary>
internal sealed class IosBatteryMonitor : IDisposable
{
    private readonly NSObject _levelObserver;
    private readonly NSObject _stateObserver;
    private float _level = -1;
    private int _state;

    public IosBatteryMonitor()
    {
        UIApplication.EnsureUIThread();
        UIDevice.CurrentDevice.BatteryMonitoringEnabled = true;
        Refresh();
        _levelObserver = UIDevice.Notifications.ObserveBatteryLevelDidChange((_, _) => Refresh());
        _stateObserver = UIDevice.Notifications.ObserveBatteryStateDidChange((_, _) => Refresh());
    }

    /// <summary>Charge in percent, or null when iOS does not report it (the simulator reports no battery).</summary>
    public double? ChargePercent => Volatile.Read(ref _level) is >= 0f and var level ? Math.Round(level * 100.0, 1) : null;

    public UIDeviceBatteryState State => (UIDeviceBatteryState)Volatile.Read(ref _state);

    public void Dispose()
    {
        _levelObserver.Dispose();
        _stateObserver.Dispose();
    }

    private void Refresh()
    {
        var device = UIDevice.CurrentDevice;
        Volatile.Write(ref _level, device.BatteryLevel);
        Volatile.Write(ref _state, (int)device.BatteryState);
    }
}
