package io.github.hardwarebenchmark.java.run;

import io.github.hardwarebenchmark.java.core.EngineEnvironment;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.PowerInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.StorageDeviceInfo;
import io.github.hardwarebenchmark.java.device.RuntimeDescription;
import io.github.hardwarebenchmark.java.storage.StorageIo;

/** What the orchestrator needs from the device (the Android implementation lives in the app, tests use a fake). */
public interface BenchmarkPlatform {
    HardwareSnapshot captureHardware();

    PowerInfo readPowerState();

    EngineEnvironment detectEnvironment();

    /** Device that holds a path (storage target), or null. */
    StorageDeviceInfo resolveStorageDevice(String path);

    StorageIo storageIo();

    RuntimeDescription runtime();

    boolean debuggerAttached();
}
