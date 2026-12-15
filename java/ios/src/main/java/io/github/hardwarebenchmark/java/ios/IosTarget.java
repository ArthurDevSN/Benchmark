package io.github.hardwarebenchmark.java.ios;

import org.robovm.rt.bro.Bro;

/** What this build runs on: the processor architecture, and whether it is the iOS Simulator. */
final class IosTarget {
    static final boolean ARM64 = Bro.IS_ARM && Bro.IS_64BIT;

    /** Xcode's simulator sets these variables in every app it runs (an iOS device never does). */
    static final boolean SIMULATOR = System.getenv("SIMULATOR_UDID") != null || System.getenv("SIMULATOR_MODEL_IDENTIFIER") != null;

    private IosTarget() {
    }

    /** .NET's Architecture name of this process: Arm64 on devices, Arm64 or X64 in the simulator. */
    static String architecture() {
        return IosNames.architecture(Bro.IS_ARM, Bro.IS_X86, Bro.IS_64BIT);
    }

    /** The .NET runtime identifier: ios-arm64, iossimulator-arm64 or iossimulator-x64. */
    static String runtimeIdentifier() {
        return IosNames.runtimeIdentifier(SIMULATOR, architecture());
    }
}
