package io.github.hardwarebenchmark.java.ios;

import io.github.hardwarebenchmark.java.core.EngineEnvironment;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.PowerInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.StorageDeviceInfo;
import io.github.hardwarebenchmark.java.device.RuntimeDescription;
import io.github.hardwarebenchmark.java.run.BenchmarkPlatform;
import io.github.hardwarebenchmark.java.storage.StorageIo;

import java.io.File;

/** The device as the orchestrator sees it: iOS hardware information, app storage and the RoboVM runtime. */
public final class IosPlatform implements BenchmarkPlatform {
    private final IosHardware hardware;
    private final StorageIo storageIo;

    IosPlatform(IosHardware hardware, long pageSize) {
        this.hardware = hardware;
        this.storageIo = new IosStorageIo(pageSize);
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
        return hardware.detectEnvironment();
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
        return hardware.runtime();
    }

    /** RoboVM's debugger runs only from an IDE launch; the app cannot see it, and release builds have none. */
    @Override
    public boolean debuggerAttached() {
        return false;
    }

    /** The folder the storage tests write in (a "StorageTest" folder is created inside it). */
    public File storageRoot() {
        return hardware.storageDirectory();
    }
}
