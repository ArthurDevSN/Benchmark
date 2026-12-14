package io.github.hardwarebenchmark.java.run;

import io.github.hardwarebenchmark.java.device.HardwareSnapshot.PowerInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.StorageDeviceInfo;
import io.github.hardwarebenchmark.java.report.Json;

import java.util.ArrayList;
import java.util.List;

/** Conditions under which a run was executed, stored with every result for reproducibility. */
public final class ExecutionConditions {
    public String runtimeVersion = "";
    public String runtimeIdentifier = "";
    public String processArchitecture = "";
    public String codeGeneration = "";
    public String garbageCollector = "";
    public boolean isOptimizedBuild;
    public boolean debuggerAttached;
    public boolean highResolutionTimer;
    public long timerFrequencyHz;
    public int logicalProcessors;
    public boolean threadAffinity;
    public PowerInfo powerAtStart = new PowerInfo();
    public PowerInfo powerAtEnd;
    public Double cpuTemperatureAtStartC;
    public Double cpuTemperatureAtEndC;
    /** System-wide CPU load right before the run (0..100), when the platform exposes it (Android does not). */
    public Double backgroundCpuLoadPercent;
    public Double monitoringIntervalMs;
    /** Device that held the storage test files (storage runs only). */
    public StorageDeviceInfo storageTarget;
    public final List<String> warnings = new ArrayList<>();

    public Json.Obj toJson() {
        return new Json.Obj()
                .add("runtimeVersion", runtimeVersion)
                .add("runtimeIdentifier", runtimeIdentifier)
                .add("processArchitecture", processArchitecture)
                .add("codeGeneration", codeGeneration)
                .add("garbageCollector", garbageCollector)
                .add("isOptimizedBuild", isOptimizedBuild)
                .add("debuggerAttached", debuggerAttached)
                .add("highResolutionTimer", highResolutionTimer)
                .add("timerFrequencyHz", timerFrequencyHz)
                .add("logicalProcessors", logicalProcessors)
                .add("threadAffinity", threadAffinity)
                .add("powerAtStart", powerAtStart.toJson())
                .add("powerAtEnd", powerAtEnd == null ? null : powerAtEnd.toJson())
                .add("cpuTemperatureAtStartC", cpuTemperatureAtStartC)
                .add("cpuTemperatureAtEndC", cpuTemperatureAtEndC)
                .add("backgroundCpuLoadPercent", backgroundCpuLoadPercent)
                .add("monitoringIntervalMs", monitoringIntervalMs)
                .add("storageTarget", storageTarget == null ? null : storageTarget.toJson())
                .add("warnings", new ArrayList<Object>(warnings));
    }
}
