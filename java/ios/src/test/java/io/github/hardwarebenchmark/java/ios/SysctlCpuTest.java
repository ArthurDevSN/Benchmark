package io.github.hardwarebenchmark.java.ios;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertNull;

import io.github.hardwarebenchmark.java.core.CacheSizes;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.CacheInfo;
import io.github.hardwarebenchmark.java.device.HardwareSnapshot.CpuInfo;

import org.junit.Test;

import java.util.Arrays;
import java.util.HashMap;
import java.util.List;
import java.util.Map;

public class SysctlCpuTest {
    /** An iPhone with an A17 Pro: two performance and four efficiency cores, as sysctl reports them. */
    private static Map<String, Long> iphone() {
        Map<String, Long> values = new HashMap<>();
        values.put("hw.physicalcpu", 6L);
        values.put("hw.logicalcpu", 6L);
        values.put("hw.nperflevels", 2L);
        values.put("hw.perflevel0.physicalcpu", 2L);
        values.put("hw.perflevel1.physicalcpu", 4L);
        values.put("hw.perflevel0.l1icachesize", 196608L);
        values.put("hw.perflevel0.l1dcachesize", 131072L);
        values.put("hw.perflevel0.l2cachesize", 16777216L);
        values.put("hw.perflevel0.cpusperl2", 2L);
        values.put("hw.perflevel1.l1icachesize", 131072L);
        values.put("hw.perflevel1.l1dcachesize", 65536L);
        values.put("hw.perflevel1.l2cachesize", 4194304L);
        values.put("hw.perflevel1.cpusperl2", 4L);
        values.put("hw.l1dcachesize", 65536L);
        values.put("hw.l2cachesize", 4194304L);
        // hw.cpufamily is 4 bytes: read as a signed int, as the .NET reader does.
        values.put("hw.cpufamily", (long) (int) 0xDA33D83DL);
        values.put("hw.optional.AdvSIMD", 1L);
        values.put("hw.optional.arm.FEAT_AES", 1L);
        values.put("hw.optional.arm.FEAT_SHA256", 1L);
        values.put("hw.optional.armv8_crc32", 1L);
        values.put("hw.optional.arm.FEAT_DotProd", 1L);
        values.put("hw.optional.arm.FEAT_SME", 0L);
        return values;
    }

    @Test
    public void readsBothClustersOfAnIphone() {
        CpuInfo cpu = SysctlCpu.read(iphone()::get, false, "Arm64", 6);
        assertEquals("Apple", cpu.vendor);
        assertEquals("Arm64", cpu.architecture);
        assertEquals(Integer.valueOf(6), cpu.physicalCores);
        assertEquals(6, cpu.logicalProcessors);
        assertEquals(Integer.valueOf(2), cpu.performanceCores);
        assertEquals(Integer.valueOf(4), cpu.efficiencyCores);
        assertEquals("CPU family 0xda33d83d", cpu.identification);
        assertNull(cpu.hypervisor);
        assertEquals("sysctl", cpu.source);
        assertEquals(Arrays.asList("NEON (AdvSIMD)", "ARMv8 AES", "ARMv8 SHA-256", "ARMv8 CRC32", "ARMv8.2 DotProd"), cpu.instructionSets);

        List<CacheInfo> caches = cpu.caches;
        assertEquals(6, caches.size());
        assertCache(caches.get(0), 1, "Data (performance cores)", 131072, 2);
        assertCache(caches.get(1), 1, "Instruction (performance cores)", 196608, 2);
        assertCache(caches.get(2), 2, "Unified (performance cores)", 16777216, 1);
        assertCache(caches.get(3), 1, "Data (efficiency cores)", 65536, 4);
        assertCache(caches.get(4), 1, "Instruction (efficiency cores)", 131072, 4);
        assertCache(caches.get(5), 2, "Unified (efficiency cores)", 4194304, 1);
    }

    @Test
    public void engineCachesAreThoseOfThePerformanceCores() {
        CacheSizes sizes = SysctlCpu.cacheSizes(iphone()::get);
        assertEquals(Long.valueOf(131072), sizes.l1DataBytes);
        assertEquals(Long.valueOf(16777216), sizes.l2Bytes);
        assertNull(sizes.l3Bytes);
    }

    @Test
    public void oneClusterWithPerformanceLevelKeysStillUsesThem() {
        Map<String, Long> values = new HashMap<>();
        values.put("hw.nperflevels", 1L);
        values.put("hw.perflevel0.l2cachesize", 8388608L);
        values.put("hw.l2cachesize", 4194304L);
        values.put("hw.l1dcachesize", 65536L);
        CacheSizes sizes = SysctlCpu.cacheSizes(values::get);
        assertEquals(Long.valueOf(8388608), sizes.l2Bytes);
        // No perflevel0 L1D: the plain key is used.
        assertEquals(Long.valueOf(65536), sizes.l1DataBytes);
    }

    @Test
    public void simulatorOnAnIntelMac() {
        Map<String, Long> values = new HashMap<>();
        values.put("hw.physicalcpu", 4L);
        values.put("hw.l1dcachesize", 32768L);
        values.put("hw.l1icachesize", 32768L);
        values.put("hw.l2cachesize", 262144L);
        values.put("hw.l3cachesize", 6291456L);
        for (String feature : new String[] {"sse2", "sse4_1", "sse4_2", "aes", "avx1_0", "avx2_0", "fma", "bmi2"}) {
            values.put("hw.optional." + feature, 1L);
        }
        values.put("hw.optional.avx512f", 0L);
        CpuInfo cpu = SysctlCpu.read(values::get, true, "X64", 8);
        assertNull(cpu.vendor);
        assertEquals("iOS Simulator", cpu.hypervisor);
        assertEquals(8, cpu.logicalProcessors);
        assertNull(cpu.performanceCores);
        assertNull(cpu.identification);
        assertEquals(Arrays.asList("SSE2", "SSE4.1", "SSE4.2", "AES-NI", "AVX", "AVX2", "FMA3", "BMI2"), cpu.instructionSets);
        assertEquals(3, cpu.caches.size());
        assertCache(cpu.caches.get(0), 1, "Data", 32768, 4);
        assertCache(cpu.caches.get(1), 1, "Instruction", 32768, 4);
        // Without cpusperl2 the number of L2 instances is unknown.
        assertCache(cpu.caches.get(2), 2, "Unified", 262144, null);

        CacheSizes sizes = SysctlCpu.cacheSizes(values::get);
        assertEquals(Long.valueOf(32768), sizes.l1DataBytes);
        assertEquals(Long.valueOf(262144), sizes.l2Bytes);
        assertEquals(Long.valueOf(6291456), sizes.l3Bytes);
    }

    private static void assertCache(CacheInfo cache, int level, String type, long size, Integer instances) {
        assertEquals(level, cache.level);
        assertEquals(type, cache.type);
        assertEquals(size, cache.sizeBytes);
        assertEquals(instances, cache.instances);
    }
}
