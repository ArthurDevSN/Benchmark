package io.github.hardwarebenchmark.java.desktop.platform;

import io.github.hardwarebenchmark.java.device.RuntimeDescription;
import java.lang.management.CompilationMXBean;
import java.lang.management.GarbageCollectorMXBean;
import java.lang.management.ManagementFactory;
import java.util.ArrayList;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Locale;
import java.util.Set;

/** The Java runtime as the reports record it: the counterpart of the .NET RuntimeInfo for the desktop JVM. */
public final class DesktopRuntime {
    public static final String APP_VERSION = "0.1.0";

    private DesktopRuntime() {
    }

    public static RuntimeDescription detect(HostOs os) {
        String process = processArchitecture(System.getProperty("os.arch", ""));
        String osArchitecture = osArchitecture(os, process);
        String version = DesktopRuntime.class.getPackage() != null && DesktopRuntime.class.getPackage().getImplementationVersion() != null
                ? DesktopRuntime.class.getPackage().getImplementationVersion()
                : APP_VERSION;
        String framework = "Java " + System.getProperty("java.version", "?") + " (" + System.getProperty("java.vm.name", "JVM") + " "
                + System.getProperty("java.vm.version", "?") + ", " + System.getProperty("java.vm.vendor", "unknown vendor") + ")";
        List<String> input = inputArguments();
        String vmInfo = System.getProperty("java.vm.info", "");
        boolean interpreted = vmInfo.contains("interpreted mode");
        boolean jdwp = false;
        for (String argument : input) {
            jdwp |= argument.startsWith("-agentlib:jdwp") || argument.startsWith("-Xrunjdwp");
        }
        String warning = interpreted
                ? "The JVM runs in interpreted mode (-Xint): results are not representative."
                : "A debugging agent (JDWP) is loaded: the JVM runs with reduced optimizations, results are not representative.";
        long heapMiB = Runtime.getRuntime().maxMemory() >> 20;
        return new RuntimeDescription(version, framework, runtimeIdentifier(os, process), osArchitecture, process, codeGeneration(vmInfo),
                garbageCollector() + ", Java heap limit " + heapMiB + " MiB", !interpreted && !jdwp, warning);
    }

    /** Garbage collections so far (all collectors), or -1 when the JVM does not count them. */
    public static long gcCount() {
        long total = 0;
        boolean known = false;
        for (GarbageCollectorMXBean bean : ManagementFactory.getGarbageCollectorMXBeans()) {
            long count = bean.getCollectionCount();
            if (count >= 0) {
                total += count;
                known = true;
            }
        }
        return known ? total : -1;
    }

    /** .NET's Architecture names: X64, Arm64, X86, Arm... */
    static String processArchitecture(String osArch) {
        String arch = osArch.toLowerCase(Locale.ROOT);
        switch (arch) {
            case "amd64":
            case "x86_64":
            case "x64":
                return "X64";
            case "aarch64":
            case "arm64":
                return "Arm64";
            case "x86":
            case "i386":
            case "i486":
            case "i586":
            case "i686":
                return "X86";
            case "arm":
            case "arm32":
            case "armv7l":
                return "Arm";
            case "riscv64":
                return "RiscV64";
            case "ppc64le":
                return "Ppc64le";
            case "s390x":
                return "S390x";
            case "loongarch64":
                return "LoongArch64";
            default:
                return arch.isEmpty() ? "Unknown" : arch;
        }
    }

    /**
     * The machine's architecture, which differs from the process's under emulation (an x64 JVM on an Arm64 Mac or
     * Windows PC), as .NET's OSArchitecture reports it.
     */
    static String osArchitecture(HostOs os, String process) {
        if (os == HostOs.WINDOWS) {
            String identifier = System.getenv("PROCESSOR_IDENTIFIER");
            if (identifier != null && identifier.toUpperCase(Locale.ROOT).startsWith("ARM")) {
                return "Arm64";
            }
            String wow = System.getenv("PROCESSOR_ARCHITEW6432");
            if (process.equals("X86") && wow != null) {
                return wow.equalsIgnoreCase("ARM64") ? "Arm64" : "X64";
            }
        } else if (os == HostOs.MACOS && process.equals("X64")) {
            String arm = Commands.run(3000, "/usr/sbin/sysctl", "-n", "hw.optional.arm64");
            if (arm != null && arm.trim().equals("1")) {
                return "Arm64";
            }
        }
        return process;
    }

    /** .NET runtime identifiers: win-x64, osx-arm64, linux-x64... */
    static String runtimeIdentifier(HostOs os, String process) {
        String prefix = os == HostOs.WINDOWS ? "win" : os == HostOs.MACOS ? "osx" : os == HostOs.LINUX ? "linux" : "unix";
        return prefix + "-" + process.toLowerCase(Locale.ROOT);
    }

    private static String codeGeneration(String vmInfo) {
        String compiler = null;
        try {
            CompilationMXBean bean = ManagementFactory.getCompilationMXBean();
            compiler = bean != null ? bean.getName() : null;
        } catch (RuntimeException | LinkageError ignored) {
            // No management support.
        }
        String name = compiler != null ? compiler : "JIT compiler unknown";
        return vmInfo.isEmpty() ? name : name + " (" + vmInfo + ")";
    }

    /** The collector family ("G1", "ZGC", "Parallel"...) from the names of its collector beans. */
    static String garbageCollector() {
        Set<String> names = new LinkedHashSet<>();
        try {
            for (GarbageCollectorMXBean bean : ManagementFactory.getGarbageCollectorMXBeans()) {
                names.add(bean.getName());
            }
        } catch (RuntimeException | LinkageError ignored) {
            // No management support.
        }
        String joined = String.join(", ", names);
        if (joined.contains("G1")) {
            return "G1 GC";
        }
        if (joined.contains("ZGC")) {
            return "ZGC";
        }
        if (joined.contains("Shenandoah")) {
            return "Shenandoah GC";
        }
        if (joined.contains("PS ")) {
            return "Parallel GC";
        }
        if (joined.contains("MarkSweepCompact") || joined.equals("Copy")) {
            return "Serial GC";
        }
        if (names.isEmpty()) {
            return "Epsilon / unknown GC";
        }
        return joined;
    }

    private static List<String> inputArguments() {
        try {
            return ManagementFactory.getRuntimeMXBean().getInputArguments();
        } catch (RuntimeException | LinkageError e) {
            return new ArrayList<>();
        }
    }
}
