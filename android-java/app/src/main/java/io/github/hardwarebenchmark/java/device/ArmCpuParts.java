package io.github.hardwarebenchmark.java.device;

import java.util.HashMap;
import java.util.Map;

/**
 * Names of ARM CPU implementers and core part numbers (MIDR_EL1 fields reported by /proc/cpuinfo), the same table as
 * the .NET app so that both describe the CPU with the same words.
 */
final class ArmCpuParts {
    private static final Map<Integer, String> IMPLEMENTERS = new HashMap<>();
    private static final Map<Long, String> PARTS = new HashMap<>();

    static {
        IMPLEMENTERS.put(0x41, "ARM");
        IMPLEMENTERS.put(0x42, "Broadcom");
        IMPLEMENTERS.put(0x43, "Cavium");
        IMPLEMENTERS.put(0x46, "Fujitsu");
        IMPLEMENTERS.put(0x48, "HiSilicon");
        IMPLEMENTERS.put(0x4e, "NVIDIA");
        IMPLEMENTERS.put(0x50, "APM");
        IMPLEMENTERS.put(0x51, "Qualcomm");
        IMPLEMENTERS.put(0x53, "Samsung");
        IMPLEMENTERS.put(0x56, "Marvell");
        IMPLEMENTERS.put(0x61, "Apple");
        IMPLEMENTERS.put(0x66, "Faraday");
        IMPLEMENTERS.put(0x69, "Intel");
        IMPLEMENTERS.put(0x6d, "Microsoft");
        IMPLEMENTERS.put(0x70, "Phytium");
        IMPLEMENTERS.put(0xc0, "Ampere");

        part(0x41, 0xd03, "Cortex-A53");
        part(0x41, 0xd04, "Cortex-A35");
        part(0x41, 0xd05, "Cortex-A55");
        part(0x41, 0xd06, "Cortex-A65");
        part(0x41, 0xd07, "Cortex-A57");
        part(0x41, 0xd08, "Cortex-A72");
        part(0x41, 0xd09, "Cortex-A73");
        part(0x41, 0xd0a, "Cortex-A75");
        part(0x41, 0xd0b, "Cortex-A76");
        part(0x41, 0xd0c, "Neoverse-N1");
        part(0x41, 0xd0d, "Cortex-A77");
        part(0x41, 0xd0e, "Cortex-A76AE");
        part(0x41, 0xd40, "Neoverse-V1");
        part(0x41, 0xd41, "Cortex-A78");
        part(0x41, 0xd42, "Cortex-A78AE");
        part(0x41, 0xd43, "Cortex-A65AE");
        part(0x41, 0xd44, "Cortex-X1");
        part(0x41, 0xd46, "Cortex-A510");
        part(0x41, 0xd47, "Cortex-A710");
        part(0x41, 0xd48, "Cortex-X2");
        part(0x41, 0xd49, "Neoverse-N2");
        part(0x41, 0xd4a, "Neoverse-E1");
        part(0x41, 0xd4b, "Cortex-A78C");
        part(0x41, 0xd4c, "Cortex-X1C");
        part(0x41, 0xd4d, "Cortex-A715");
        part(0x41, 0xd4e, "Cortex-X3");
        part(0x41, 0xd4f, "Neoverse-V2");
        part(0x41, 0xd80, "Cortex-A520");
        part(0x41, 0xd81, "Cortex-A720");
        part(0x41, 0xd82, "Cortex-X4");
        part(0x41, 0xd84, "Neoverse-V3");
        part(0x41, 0xd85, "Cortex-X925");
        part(0x41, 0xd87, "Cortex-A725");
        part(0x41, 0xd8e, "Neoverse-N3");
        part(0x48, 0xd01, "TaiShan v110 (Kunpeng 920)");
        part(0x46, 0x001, "A64FX");
        part(0x4e, 0x004, "Carmel");
        part(0x51, 0x800, "Kryo 2xx Gold");
        part(0x51, 0x801, "Kryo 2xx Silver");
        part(0x51, 0x802, "Kryo 3xx Gold");
        part(0x51, 0x803, "Kryo 3xx Silver");
        part(0x51, 0x804, "Kryo 4xx Gold");
        part(0x51, 0x805, "Kryo 4xx Silver");
        part(0x51, 0xc00, "Falkor");
        part(0x51, 0x001, "Oryon");
        part(0x61, 0x022, "Apple M1 Icestorm");
        part(0x61, 0x023, "Apple M1 Firestorm");
        part(0x61, 0x024, "Apple M1 Pro Icestorm");
        part(0x61, 0x025, "Apple M1 Pro Firestorm");
        part(0x61, 0x028, "Apple M1 Max Icestorm");
        part(0x61, 0x029, "Apple M1 Max Firestorm");
        part(0x61, 0x032, "Apple M2 Blizzard");
        part(0x61, 0x033, "Apple M2 Avalanche");
        part(0xc0, 0xac3, "Ampere-1");
        part(0xc0, 0xac4, "Ampere-1a");
    }

    private ArmCpuParts() {
    }

    private static void part(int implementer, int part, String name) {
        PARTS.put(key(implementer, part), name);
    }

    private static long key(int implementer, int part) {
        return ((long) implementer << 32) | (part & 0xFFFFFFFFL);
    }

    static String implementerName(int implementer) {
        return IMPLEMENTERS.get(implementer);
    }

    static String partName(int implementer, int part) {
        return PARTS.get(key(implementer, part));
    }
}
