package io.github.hardwarebenchmark.java.desktop.platform;

import java.lang.management.ManagementFactory;
import java.util.ArrayList;
import java.util.Collections;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Locale;
import java.util.Set;
import java.util.regex.Matcher;
import java.util.regex.Pattern;
import javax.management.ObjectName;

/**
 * What the JVM itself read with CPUID (or the AArch64 feature registers) at start-up: HotSpot prints it in its
 * VM.info diagnostic ("CPU: total 16 ... family 25 model 33 stepping 0 microcode 0x..., cx8, cmov, ... avx2, aes"),
 * which a Java program can read through the DiagnosticCommand MBean. Other JVMs give nothing.
 */
public final class JvmCpuInfo {
    private static final Pattern SIGNATURE = Pattern.compile("family (\\d+) model (\\d+) stepping (\\d+)");
    private static volatile JvmCpuInfo cached;

    public final Integer family;
    public final Integer model;
    public final Integer stepping;
    /** Lower-case feature names as HotSpot reports them ("sse4.2", "avx512f", "asimd"...). */
    public final Set<String> features;

    JvmCpuInfo(Integer family, Integer model, Integer stepping, Set<String> features) {
        this.family = family;
        this.model = model;
        this.stepping = stepping;
        this.features = Collections.unmodifiableSet(features);
    }

    public static JvmCpuInfo get() {
        JvmCpuInfo info = cached;
        if (info == null) {
            info = parse(vmInfo());
            cached = info;
        }
        return info;
    }

    static JvmCpuInfo parse(String vmInfo) {
        Set<String> features = new LinkedHashSet<>();
        Integer family = null;
        Integer model = null;
        Integer stepping = null;
        if (vmInfo != null) {
            for (String line : vmInfo.split("\n")) {
                if (!line.startsWith("CPU: total")) {
                    continue;
                }
                Matcher signature = SIGNATURE.matcher(line);
                if (signature.find()) {
                    family = Integer.valueOf(signature.group(1));
                    model = Integer.valueOf(signature.group(2));
                    stepping = Integer.valueOf(signature.group(3));
                }
                for (String part : line.split(",")) {
                    String feature = part.trim().toLowerCase(Locale.ROOT);
                    if (!feature.isEmpty() && !feature.contains(" ")) {
                        features.add(feature);
                    }
                }
                break;
            }
        }
        return new JvmCpuInfo(family, model, stepping, features);
    }

    /** "Family 6 (0x6), Model 207 (0xCF), Stepping 2", the .NET X86CpuId signature, or null on other CPUs. */
    public String signature() {
        return family == null || model == null || stepping == null ? null
                : String.format(Locale.ROOT, "Family %d (0x%X), Model %d (0x%X), Stepping %d", family, family, model, model, stepping);
    }

    /**
     * The instruction sets in the .NET IsaSupport names and in the order of its ToNames (the Windows reports keep it;
     * the macOS ones sort the list).
     */
    public List<String> instructionSets(boolean arm) {
        Set<String> names = new LinkedHashSet<>();
        if (arm) {
            add(names, "simd", "NEON (AdvSIMD)"); // HotSpot's name
            add(names, "asimd", "NEON (AdvSIMD)"); // the Linux name
            add(names, "aes", "ARMv8 AES");
            add(names, "sha256", "ARMv8 SHA-256");
            add(names, "sha2", "ARMv8 SHA-256");
            add(names, "crc32", "ARMv8 CRC32");
            add(names, "dotprod", "ARMv8.2 DotProd");
            add(names, "asimddp", "ARMv8.2 DotProd");
        } else {
            add(names, "sse2", "SSE2");
            add(names, "sse4.1", "SSE4.1");
            add(names, "sse4.2", "SSE4.2");
            add(names, "popcnt", "POPCNT");
            add(names, "aes", "AES-NI");
            add(names, "avx", "AVX");
            add(names, "avx2", "AVX2");
            add(names, "fma", "FMA3");
            add(names, "bmi2", "BMI2");
            add(names, "avx512f", "AVX-512F");
            add(names, "avx512bw", "AVX-512BW");
            add(names, "avx512vl", "AVX-512VL");
        }
        return new ArrayList<>(names);
    }

    /** True when the CPU said it runs under a hypervisor (CPUID leaf 1, ECX bit 31). */
    public boolean hypervisorBit() {
        return features.contains("hv");
    }

    private void add(Set<String> names, String feature, String name) {
        if (features.contains(feature)) {
            names.add(name);
        }
    }

    private static String vmInfo() {
        try {
            Object output = ManagementFactory.getPlatformMBeanServer().invoke(new ObjectName("com.sun.management:type=DiagnosticCommand"),
                    "vmInfo", new Object[] {null}, new String[] {String[].class.getName()});
            return output instanceof String ? (String) output : null;
        } catch (Exception | LinkageError e) {
            return null;
        }
    }
}
