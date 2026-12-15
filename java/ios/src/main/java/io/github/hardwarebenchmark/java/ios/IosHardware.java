package io.github.hardwarebenchmark.java.ios;

import io.github.hardwarebenchmark.java.core.EngineEnvironment;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.BatteryInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.BatteryState;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.GpuInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.GpuType;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.MemoryInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.OsThermalState;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.PowerInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.PowerSource;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.StorageDeviceInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.SystemInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.VolumeInfo;
import io.github.hardwarebenchmark.java.device.RuntimeDescription;

import org.robovm.apple.foundation.Foundation;
import org.robovm.apple.foundation.NSAutoreleasePool;
import org.robovm.apple.foundation.NSProcessInfo;
import org.robovm.apple.foundation.NSProcessInfoThermalState;
import org.robovm.apple.metal.MTLDevice;
import org.robovm.apple.uikit.UIDevice;
import org.robovm.apple.uikit.UIDeviceBatteryState;

import java.io.File;
import java.util.ArrayList;
import java.util.List;

/**
 * iOS hardware information from public interfaces only, as the .NET IosHardwareInfoProvider: sysctl (core counts,
 * caches, model identifier), NSProcessInfo (memory, thermal state, Low Power Mode), os_proc_available_memory, Metal
 * (GPU name) and UIDevice (battery). iOS does not give apps the processor name, clocks, temperatures or power; those
 * stay unavailable instead of being looked up in a model table.
 *
 * <p>Two values stay on the device, as Apple's rules for these interfaces require (they may not leave the device,
 * and a report is shared): the system uptime and the free space of the volume. The storage tests still check the
 * free space before they write.
 */
final class IosHardware {
    private final BatteryMonitor battery;
    private final DeviceNames names;
    private final RuntimeDescription runtime;
    private final File storageDirectory;

    IosHardware(BatteryMonitor battery, DeviceNames names, RuntimeDescription runtime, File storageDirectory) {
        this.battery = battery;
        this.names = names;
        this.runtime = runtime;
        this.storageDirectory = storageDirectory;
    }

    RuntimeDescription runtime() {
        return runtime;
    }

    File storageDirectory() {
        return storageDirectory;
    }

    HardwareSnapshot capture() {
        try (NSAutoreleasePool pool = new NSAutoreleasePool()) {
            HardwareSnapshot snapshot = new HardwareSnapshot();
            snapshot.diagnostics.add("iOS does not give apps the processor name, clock frequencies, temperatures or power draw without private interfaces: they are shown as unavailable.");
            snapshot.diagnostics.add("Memory type and speed, the storage device model and SMART data are not exposed by iOS.");
            snapshot.diagnostics.add("Available memory is what iOS still lets this app allocate (os_proc_available_memory), not the free memory of the whole device.");
            if (IosTarget.SIMULATOR) {
                snapshot.diagnostics.add("Running in the iOS Simulator: the measurements describe the Mac that runs it, not an iOS device.");
            }
            snapshot.cpu = SysctlCpu.read(Darwin::sysctlLong, IosTarget.SIMULATOR, IosTarget.architecture(), Runtime.getRuntime().availableProcessors());
            snapshot.gpus = readGpus(snapshot.diagnostics);
            snapshot.memory = readMemory();
            StorageDeviceInfo volume = resolveStorageDevice(storageDirectory.getPath());
            if (volume != null) {
                snapshot.storage.add(volume);
            }
            snapshot.system = readSystem();
            snapshot.battery = readBattery();
            snapshot.power = readPowerState();
            return snapshot;
        }
    }

    MemoryInfo readMemory() {
        MemoryInfo memory = new MemoryInfo();
        long total = NSProcessInfo.getSharedProcessInfo().getPhysicalMemory();
        long available = Darwin.availableMemory();
        memory.totalBytes = total > 0 ? total : null;
        memory.availableBytes = available > 0 ? available : null;
        memory.source = "NSProcessInfo.physicalMemory, os_proc_available_memory (memory this app may still use)";
        return memory;
    }

    PowerInfo readPowerState() {
        try (NSAutoreleasePool pool = new NSAutoreleasePool()) {
            NSProcessInfo info = NSProcessInfo.getSharedProcessInfo();
            boolean lowPower = info.isLowPowerModeEnabled();
            UIDeviceBatteryState state = battery.state();
            PowerInfo power = new PowerInfo();
            if (state == UIDeviceBatteryState.Unplugged) {
                power.source = PowerSource.Battery;
            } else if (state == UIDeviceBatteryState.Charging || state == UIDeviceBatteryState.Full) {
                power.source = PowerSource.Ac;
            } else {
                power.source = PowerSource.Unknown;
            }
            power.powerMode = lowPower ? "Low Power Mode" : null;
            power.lowPowerMode = lowPower;
            power.thermalState = thermalState(info.getThermalState());
            return power;
        }
    }

    BatteryInfo readBattery() {
        UIDeviceBatteryState state = battery.state();
        Double charge = battery.chargePercent();
        if (state == UIDeviceBatteryState.Unknown && charge == null) {
            return null;
        }
        BatteryInfo info = new BatteryInfo();
        info.chargePercent = charge;
        if (state == UIDeviceBatteryState.Unplugged) {
            info.state = BatteryState.Discharging;
        } else if (state == UIDeviceBatteryState.Charging) {
            info.state = BatteryState.Charging;
        } else if (state == UIDeviceBatteryState.Full) {
            info.state = BatteryState.Full;
        } else {
            info.state = BatteryState.Unknown;
        }
        return info;
    }

    /** What the engine needs to size its tests: memory, caches, page size and the storage test folder. */
    EngineEnvironment detectEnvironment() {
        long total = NSProcessInfo.getSharedProcessInfo().getPhysicalMemory();
        long available = Darwin.availableMemory();
        long heap = Runtime.getRuntime().maxMemory();
        Long page = Darwin.sysctlLong("hw.pagesize");
        return new EngineEnvironment(true, Runtime.getRuntime().availableProcessors(), total, available > 0 ? available : null,
                SysctlCpu.cacheSizes(Darwin::sysctlLong),
                // RoboVM's heap has no limit of its own (iOS limits the whole app): the physical memory stands for it.
                heap > 0 && (total <= 0 || heap < total) ? heap : total,
                storageDirectory, page != null && page > 0 ? page : 16384);
    }

    /** Capacity of the volume that holds {@code path} (iOS names no storage device). */
    StorageDeviceInfo resolveStorageDevice(String path) {
        File existing = Darwin.existing(new File(path));
        if (existing == null) {
            return null;
        }
        Darwin.Volume volume = Darwin.volume(existing.getPath());
        String mount = volume != null ? volume.mountPoint : null;
        String type = volume != null ? volume.fileSystem : null;
        long total = volume != null ? volume.totalBytes : existing.getTotalSpace();
        if (total <= 0) {
            return null;
        }
        StorageDeviceInfo info = new StorageDeviceInfo();
        info.capacityBytes = total;
        info.volumes.add(new VolumeInfo(mount, type, total, null));
        info.source = "statfs (the app's volume)";
        return info;
    }

    private List<GpuInfo> readGpus(List<String> diagnostics) {
        List<GpuInfo> gpus = new ArrayList<>();
        MTLDevice device = MTLDevice.getSystemDefaultDevice();
        if (device == null) {
            diagnostics.add("Metal reported no GPU.");
            return gpus;
        }
        GpuInfo gpu = new GpuInfo();
        gpu.name = device.getName();
        gpu.vendor = "Apple";
        // Memory Metal recommends the app's GPU work stays within, out of the shared system memory (iOS 16+).
        if (Foundation.getMajorSystemVersion() >= 16) {
            long workingSet = device.getRecommendedMaxWorkingSetSize();
            gpu.sharedMemoryBytes = workingSet > 0 ? workingSet : null;
        }
        gpu.type = GpuType.Integrated;
        gpu.typeSource = "API (Metal: unified memory)";
        gpu.supportedApis.add("Metal");
        gpu.source = "Metal (MTLCreateSystemDefaultDevice)";
        gpus.add(gpu);
        return gpus;
    }

    private SystemInfo readSystem() {
        // The simulator reports the Mac's architecture as hw.machine; Xcode passes the simulated model separately.
        String machine = Darwin.sysctlString("hw.machine");
        if (IosTarget.SIMULATOR && System.getenv("SIMULATOR_MODEL_IDENTIFIER") != null) {
            machine = System.getenv("SIMULATOR_MODEL_IDENTIFIER");
        }
        SystemInfo system = new SystemInfo();
        system.osName = names.systemName != null ? names.systemName : "iOS";
        system.osVersion = names.systemVersion;
        system.kernelVersion = Darwin.sysctlString("kern.osrelease");
        system.osArchitecture = runtime.osArchitecture;
        system.processArchitecture = runtime.processArchitecture;
        system.deviceManufacturer = "Apple";
        system.deviceModel = IosNames.deviceModel(names.model, machine);
        system.runtimeVersion = runtime.frameworkDescription;
        system.runtimeIdentifier = runtime.runtimeIdentifier;
        system.isVirtualMachine = IosTarget.SIMULATOR ? Boolean.TRUE : null;
        return system;
    }

    private static OsThermalState thermalState(NSProcessInfoThermalState state) {
        if (state == NSProcessInfoThermalState.Nominal) {
            return OsThermalState.Nominal;
        }
        if (state == NSProcessInfoThermalState.Fair) {
            return OsThermalState.Fair;
        }
        if (state == NSProcessInfoThermalState.Serious) {
            return OsThermalState.Serious;
        }
        if (state == NSProcessInfoThermalState.Critical) {
            return OsThermalState.Critical;
        }
        return OsThermalState.Unknown;
    }

    /** Names UIKit reports for the device; read once on the main thread at launch (never the user's device name). */
    static final class DeviceNames {
        final String systemName;
        final String systemVersion;
        final String model;

        private DeviceNames(String systemName, String systemVersion, String model) {
            this.systemName = systemName;
            this.systemVersion = systemVersion;
            this.model = model;
        }

        /** On the main thread. */
        static DeviceNames read() {
            UIDevice device = UIDevice.getCurrentDevice();
            return new DeviceNames(IosNames.blankToNull(device.getSystemName()), IosNames.blankToNull(device.getSystemVersion()),
                    IosNames.blankToNull(device.getModel()));
        }
    }
}
