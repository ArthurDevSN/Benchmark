package io.github.hardwarebenchmark.java.ios;

import org.robovm.apple.foundation.NSObject;
import org.robovm.apple.uikit.UIDevice;
import org.robovm.apple.uikit.UIDeviceBatteryState;

/**
 * Battery level and state from UIDevice, as the .NET IosBatteryMonitor: UIKit is only used on the main thread.
 * Monitoring is enabled when the monitor is created (at launch, on the main thread) and the values are refreshed by
 * UIKit's change notifications, which arrive on the main thread. Any thread can read the cached values.
 */
final class BatteryMonitor {
    private volatile float level = -1f;
    private volatile UIDeviceBatteryState state = UIDeviceBatteryState.Unknown;
    // Kept so that the observers live as long as the monitor (the app's lifetime).
    @SuppressWarnings({"unused", "FieldCanBeLocal"})
    private final NSObject levelObserver;
    @SuppressWarnings({"unused", "FieldCanBeLocal"})
    private final NSObject stateObserver;

    /** On the main thread. */
    BatteryMonitor() {
        UIDevice.getCurrentDevice().setBatteryMonitoringEnabled(true);
        refresh();
        levelObserver = UIDevice.Notifications.observeBatteryLevelDidChange(this::refresh);
        stateObserver = UIDevice.Notifications.observeBatteryStateDidChange(this::refresh);
    }

    /** Charge in percent, or null when iOS does not report it (the simulator reports no battery). */
    Double chargePercent() {
        return IosNames.batteryPercent(level);
    }

    UIDeviceBatteryState state() {
        return state;
    }

    private void refresh() {
        UIDevice device = UIDevice.getCurrentDevice();
        level = device.getBatteryLevel();
        UIDeviceBatteryState current = device.getBatteryState();
        state = current != null ? current : UIDeviceBatteryState.Unknown;
    }
}
