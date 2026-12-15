package io.github.hardwarebenchmark.java.desktop.platform;

import io.github.hardwarebenchmark.java.core.CacheSizes;
import io.github.hardwarebenchmark.java.core.EngineEnvironment;
import io.github.hardwarebenchmark.java.desktop.storage.DesktopStorageIo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.MemoryInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.PowerInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.StorageDeviceInfo;
import io.github.hardwarebenchmark.java.device.RuntimeDescription;
import io.github.hardwarebenchmark.java.run.BenchmarkPlatform;
import io.github.hardwarebenchmark.java.storage.StorageIo;

import java.io.File;

/** The computer as the orchestrator sees it: the hardware reader of the operating system, direct file I/O and the JVM. */
public final class DesktopPlatform implements BenchmarkPlatform {
    private final HostOs os;
    private final RuntimeDescription runtime;
    private final DesktopHardware hardware;
    private final StorageIo storageIo;
    private final File storageRoot;

    public DesktopPlatform(HostOs os) {
        this(os, DesktopPaths.benchmarkRoot(os));
    }

    public DesktopPlatform(HostOs os, File storageRoot) {
        this.os = os;
        this.runtime = DesktopRuntime.detect(os);
        this.hardware = createHardware(os, runtime);
        this.storageIo = new DesktopStorageIo(os);
        this.storageRoot = storageRoot;
    }

    private static DesktopHardware createHardware(HostOs os, RuntimeDescription runtime) {
        switch (os) {
            case WINDOWS:
                return new WindowsHardware(runtime);
            case MACOS:
                return new MacHardware(runtime);
            default:
                return new LinuxDesktopHardware(runtime);
        }
    }

    public HostOs os() {
        return os;
    }

    public DesktopHardware hardware() {
        return hardware;
    }

    /** Folder that holds the default StorageTest folder of the storage tests. */
    public File storageRoot() {
        return storageRoot;
    }

    @Override
    public HardwareSnapshot captureHardware() {
        return hardware.capture();
    }

    @Override
    public PowerInfo readPowerState() {
        return hardware.readPowerState();
    }

    @Override
    public EngineEnvironment detectEnvironment() {
        MemoryInfo memory;
        try {
            memory = hardware.readMemory();
        } catch (RuntimeException ex) {
            memory = new MemoryInfo();
        }
        CacheSizes caches;
        try {
            caches = hardware.readCacheSizes();
        } catch (RuntimeException ex) {
            caches = CacheSizes.UNKNOWN;
        }
        long pageSize;
        try {
            pageSize = hardware.pageSize();
        } catch (RuntimeException ex) {
            pageSize = 4096;
        }
        return new EngineEnvironment(false, Runtime.getRuntime().availableProcessors(), memory.totalBytes == null ? 0 : memory.totalBytes,
                memory.availableBytes, caches, Runtime.getRuntime().maxMemory(), storageRoot, pageSize > 0 ? pageSize : 4096);
    }

    @Override
    public StorageDeviceInfo resolveStorageDevice(String path) {
        return hardware.resolveStorageDevice(path);
    }

    @Override
    public StorageIo storageIo() {
        return storageIo;
    }

    @Override
    public RuntimeDescription runtime() {
        return runtime;
    }

    /**
     * Always false: a JVM cannot tell whether a debugger is connected to its JDWP agent. A loaded agent already marks
     * the runtime as not optimized, with its own warning.
     */
    @Override
    public boolean debuggerAttached() {
        return false;
    }
}
