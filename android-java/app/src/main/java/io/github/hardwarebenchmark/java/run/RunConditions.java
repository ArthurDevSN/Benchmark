package io.github.hardwarebenchmark.java.run;

import io.github.hardwarebenchmark.java.device.HardwareSnapshot;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.OsThermalState;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.PowerInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.PowerSource;
import io.github.hardwarebenchmark.java.device.RuntimeDescription;

/** Records the conditions of a run and warns about those known to distort measurements (as the .NET RunConditions). */
public final class RunConditions {
    private RunConditions() {
    }

    public static ExecutionConditions capture(HardwareSnapshot hardware, PowerInfo power, RuntimeDescription runtime, boolean debuggerAttached,
            int logicalProcessors) {
        ExecutionConditions conditions = new ExecutionConditions();
        if (debuggerAttached) {
            conditions.warnings.add("A debugger is attached: results are not representative.");
        }
        if (!runtime.isOptimizedBuild) {
            conditions.warnings.add("This is a debuggable (Debug) build of the app: ART runs it with reduced optimizations, results are not representative.");
        }
        if (power.source == PowerSource.Battery) {
            conditions.warnings.add("Running on battery: the power policy may limit performance.");
        }
        if (Boolean.TRUE.equals(power.lowPowerMode)) {
            conditions.warnings.add("Low power mode is enabled: performance is limited by the operating system.");
        }
        if (power.thermalState == OsThermalState.Serious || power.thermalState == OsThermalState.Critical) {
            conditions.warnings.add("The operating system reports thermal pressure (" + power.thermalState + ") before the run.");
        }
        // The provider's verdict comes first; the hypervisor alone decides only when the provider could not tell.
        boolean virtual = hardware.system.isVirtualMachine != null ? hardware.system.isVirtualMachine : hardware.cpu.hypervisor != null;
        if (virtual) {
            String hypervisor = hardware.cpu.hypervisor != null ? " (" + hardware.cpu.hypervisor + ")" : "";
            conditions.warnings.add("Running in a virtual machine" + hypervisor + ": results depend on the host and on other guests.");
        }

        conditions.runtimeVersion = runtime.frameworkDescription;
        conditions.runtimeIdentifier = runtime.runtimeIdentifier;
        conditions.processArchitecture = runtime.processArchitecture;
        conditions.codeGeneration = runtime.codeGeneration;
        conditions.garbageCollector = runtime.garbageCollector;
        conditions.isOptimizedBuild = runtime.isOptimizedBuild;
        conditions.debuggerAttached = debuggerAttached;
        conditions.highResolutionTimer = true; // System.nanoTime: CLOCK_MONOTONIC with nanosecond resolution
        conditions.timerFrequencyHz = 1_000_000_000L;
        conditions.logicalProcessors = logicalProcessors;
        conditions.threadAffinity = false; // Java cannot pin threads to cores
        conditions.powerAtStart = power;
        return conditions;
    }
}
