package io.github.hardwarebenchmark.java.ui;

import android.content.Context;

import io.github.hardwarebenchmark.java.core.EngineEnvironment;
import io.github.hardwarebenchmark.java.device.AndroidHardware;
import io.github.hardwarebenchmark.java.device.AndroidRuntime;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.PowerInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.StorageDeviceInfo;
import io.github.hardwarebenchmark.java.device.RuntimeDescription;
import io.github.hardwarebenchmark.java.run.BenchmarkPlatform;
import io.github.hardwarebenchmark.java.storage.AndroidStorageIo;
import io.github.hardwarebenchmark.java.storage.StorageIo;

/** The device as the orchestrator sees it: Android hardware information, app storage and the ART runtime. */
public final class AndroidPlatform implements BenchmarkPlatform {
    private final AndroidHardware hardware;
    private final StorageIo storageIo = new AndroidStorageIo();

    public AndroidPlatform(Context context) {
        this.hardware = new AndroidHardware(context, AndroidRuntime.detect(context));
    }

    public AndroidHardware hardware() {
        return hardware;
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

    @Override
    public boolean debuggerAttached() {
        return AndroidRuntime.debuggerAttached();
    }
}
