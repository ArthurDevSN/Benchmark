package io.github.hardwarebenchmark.java.desktop.platform;

import io.github.hardwarebenchmark.java.core.CacheSizes;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.MemoryInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.PowerInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.StorageDeviceInfo;

/** Hardware information of one desktop operating system (the .NET IHardwareInfoProvider). */
public interface DesktopHardware {
    HardwareSnapshot capture();

    MemoryInfo readMemory();

    PowerInfo readPowerState();

    CacheSizes readCacheSizes();

    /** The device holding a path, or null. */
    StorageDeviceInfo resolveStorageDevice(String path);

    /** Memory page size in bytes. */
    long pageSize();
}
