package io.github.hardwarebenchmark.java.ios;

import io.github.hardwarebenchmark.java.core.CacheSizes;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.CacheInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.CpuInfo;

import java.util.List;
import java.util.function.Function;

/**
 * The processor of an iPhone or iPad from sysctl, as the .NET IosHardwareInfoProvider reads it: core counts of the
 * performance and efficiency clusters, their caches and the CPU family. iOS gives apps no processor name or clock.
 * Takes the sysctl lookup as a function so that the rules can be tested off the device.
 */
final class SysctlCpu {
    /**
     * Instruction set extensions the hardware reports (hw.optional.*), named and ordered as the .NET IsaSupport names
     * them. The x86 ones only appear in the simulator on an Intel Mac.
     */
    static final String[][] FEATURES = {
        {"hw.optional.sse2", "SSE2"},
        {"hw.optional.sse4_1", "SSE4.1"},
        {"hw.optional.sse4_2", "SSE4.2"},
        {"hw.optional.aes", "AES-NI"},
        {"hw.optional.avx1_0", "AVX"},
        {"hw.optional.avx2_0", "AVX2"},
        {"hw.optional.fma", "FMA3"},
        {"hw.optional.bmi2", "BMI2"},
        {"hw.optional.avx512f", "AVX-512F"},
        {"hw.optional.avx512bw", "AVX-512BW"},
        {"hw.optional.avx512vl", "AVX-512VL"},
        {"hw.optional.AdvSIMD", "NEON (AdvSIMD)"},
        {"hw.optional.arm.FEAT_AES", "ARMv8 AES"},
        {"hw.optional.arm.FEAT_SHA256", "ARMv8 SHA-256"},
        {"hw.optional.armv8_crc32", "ARMv8 CRC32"},
        {"hw.optional.arm.FEAT_DotProd", "ARMv8.2 DotProd"},
    };

    private SysctlCpu() {
    }

    static CpuInfo read(Function<String, Long> sysctl, boolean simulator, String architecture, int availableProcessors) {
        CpuInfo cpu = new CpuInfo();
        Integer physical = toInt(sysctl.apply("hw.physicalcpu"));
        Long levels = sysctl.apply("hw.nperflevels");
        if (levels != null && levels > 1) {
            cpu.performanceCores = toInt(sysctl.apply("hw.perflevel0.physicalcpu"));
            cpu.efficiencyCores = toInt(sysctl.apply("hw.perflevel1.physicalcpu"));
            addClusterCaches(cpu.caches, sysctl, "hw.perflevel0.", cpu.performanceCores, " (performance cores)");
            addClusterCaches(cpu.caches, sysctl, "hw.perflevel1.", cpu.efficiencyCores, " (efficiency cores)");
        } else {
            addClusterCaches(cpu.caches, sysctl, "hw.", physical, "");
        }
        // Every iOS device runs on an Apple chip; the simulator runs on the Mac's processor, which is not named here.
        cpu.vendor = simulator ? null : "Apple";
        cpu.architecture = architecture;
        cpu.physicalCores = physical;
        Integer logical = toInt(sysctl.apply("hw.logicalcpu"));
        cpu.logicalProcessors = logical != null ? logical : availableProcessors;
        cpu.identification = IosNames.cpuIdentification(sysctl.apply("hw.cpufamily"));
        for (String[] feature : FEATURES) {
            Long value = sysctl.apply(feature[0]);
            if (value != null && value != 0) {
                cpu.instructionSets.add(feature[1]);
            }
        }
        cpu.hypervisor = simulator ? "iOS Simulator" : null;
        cpu.source = "sysctl";
        return cpu;
    }

    /** Cache sizes for the engine: performance-core L1D and L2 (Apple chips expose no L3 to apps). */
    static CacheSizes cacheSizes(Function<String, Long> sysctl) {
        Long levels = sysctl.apply("hw.nperflevels");
        String prefix = (levels != null ? levels : 1) > 1 || sysctl.apply("hw.perflevel0.l2cachesize") != null ? "hw.perflevel0." : "hw.";
        Long l3 = sysctl.apply("hw.l3cachesize");
        return new CacheSizes(firstNonNull(sysctl.apply(prefix + "l1dcachesize"), sysctl.apply("hw.l1dcachesize")),
                firstNonNull(sysctl.apply(prefix + "l2cachesize"), sysctl.apply("hw.l2cachesize")),
                l3 != null && l3 > 0 ? l3 : null);
    }

    private static void addClusterCaches(List<CacheInfo> caches, Function<String, Long> sysctl, String prefix, Integer cores, String suffix) {
        Long l1d = sysctl.apply(prefix + "l1dcachesize");
        if (l1d != null && l1d > 0) {
            caches.add(new CacheInfo(1, "Data" + suffix, l1d, cores));
        }
        Long l1i = sysctl.apply(prefix + "l1icachesize");
        if (l1i != null && l1i > 0) {
            caches.add(new CacheInfo(1, "Instruction" + suffix, l1i, cores));
        }
        Long l2 = sysctl.apply(prefix + "l2cachesize");
        if (l2 != null && l2 > 0) {
            Long perL2 = sysctl.apply(prefix + "cpusperl2");
            Integer instances = cores != null && perL2 != null && perL2 > 0 ? (int) Math.max(1, cores / perL2) : null;
            caches.add(new CacheInfo(2, "Unified" + suffix, l2, instances));
        }
    }

    private static Integer toInt(Long value) {
        return value == null ? null : (int) (long) value;
    }

    private static Long firstNonNull(Long first, Long second) {
        return first != null ? first : second;
    }
}
