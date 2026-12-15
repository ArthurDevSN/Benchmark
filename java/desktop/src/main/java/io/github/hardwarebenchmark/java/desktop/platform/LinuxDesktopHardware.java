package io.github.hardwarebenchmark.java.desktop.platform;

import io.github.hardwarebenchmark.java.core.CacheSizes;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.MemoryInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.PowerInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.StorageDeviceInfo;
import io.github.hardwarebenchmark.java.device.LinuxHardware;
import io.github.hardwarebenchmark.java.device.LinuxPaths;
import io.github.hardwarebenchmark.java.device.RuntimeDescription;

/**
 * Linux desktops and servers: the shared /proc and /sys reader in its desktop flavor (CPUID strings, the hypervisor
 * by name, displays from DRM and the battery from power_supply), as the .NET Linux provider.
 */
public final class LinuxDesktopHardware implements DesktopHardware {
    private final LinuxHardware linux;

    public LinuxDesktopHardware(RuntimeDescription runtime) {
        // The host name is never collected: the .NET apps remove it from exports by default, and the report hash excludes it.
        linux = LinuxHardware.forDesktop(LinuxPaths.LIVE, new LinuxHardware.RuntimeIdentity(runtime.osArchitecture, runtime.processArchitecture,
                runtime.frameworkDescription, runtime.runtimeIdentifier, null), Hypervisors::detectLinux);
    }

    @Override
    public HardwareSnapshot capture() {
        return linux.capture();
    }

    @Override
    public MemoryInfo readMemory() {
        return linux.readMemory();
    }

    @Override
    public PowerInfo readPowerState() {
        return linux.readPowerState();
    }

    @Override
    public CacheSizes readCacheSizes() {
        return linux.readCacheSizes();
    }

    @Override
    public StorageDeviceInfo resolveStorageDevice(String path) {
        return linux.resolveStorageDevice(path);
    }

    @Override
    public long pageSize() {
        String size = Commands.run(5000, "getconf", "PAGESIZE");
        try {
            long value = size == null ? 0 : Long.parseLong(size.trim());
            return value > 0 ? value : 4096;
        } catch (NumberFormatException e) {
            return 4096;
        }
    }
}
