package io.github.hardwarebenchmark.java.device;

/** How this process executes code, recorded with every result (the counterpart of the .NET RuntimeInfo). */
public final class RuntimeDescription {
    public final String appVersion;
    public final String frameworkDescription;
    public final String runtimeIdentifier;
    public final String osArchitecture;
    public final String processArchitecture;
    public final String codeGeneration;
    public final String garbageCollector;
    /** False for a debug build (debuggable APK, debugger-friendly JVM...): the results are not representative. */
    public final boolean isOptimizedBuild;
    /** The warning a run records when {@link #isOptimizedBuild} is false: why the code runs with fewer optimizations. */
    public final String unoptimizedWarning;

    public RuntimeDescription(String appVersion, String frameworkDescription, String runtimeIdentifier, String osArchitecture,
            String processArchitecture, String codeGeneration, String garbageCollector, boolean isOptimizedBuild) {
        this(appVersion, frameworkDescription, runtimeIdentifier, osArchitecture, processArchitecture, codeGeneration, garbageCollector,
                isOptimizedBuild, GENERIC_UNOPTIMIZED_WARNING);
    }

    public RuntimeDescription(String appVersion, String frameworkDescription, String runtimeIdentifier, String osArchitecture,
            String processArchitecture, String codeGeneration, String garbageCollector, boolean isOptimizedBuild, String unoptimizedWarning) {
        this.appVersion = appVersion;
        this.frameworkDescription = frameworkDescription;
        this.runtimeIdentifier = runtimeIdentifier;
        this.osArchitecture = osArchitecture;
        this.processArchitecture = processArchitecture;
        this.codeGeneration = codeGeneration;
        this.garbageCollector = garbageCollector;
        this.isOptimizedBuild = isOptimizedBuild;
        this.unoptimizedWarning = unoptimizedWarning != null ? unoptimizedWarning : GENERIC_UNOPTIMIZED_WARNING;
    }

    public static final String GENERIC_UNOPTIMIZED_WARNING =
            "The Java runtime runs this app with reduced optimizations: results are not representative.";
}
