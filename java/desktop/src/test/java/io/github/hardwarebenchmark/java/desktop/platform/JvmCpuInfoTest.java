package io.github.hardwarebenchmark.java.desktop.platform;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertNull;
import static org.junit.Assert.assertTrue;

import java.util.Arrays;
import java.util.Collections;

import org.junit.Test;

/** The CPU line of HotSpot's VM.info, read as the .NET engine reads CPUID. */
public final class JvmCpuInfoTest {
    /** HotSpot 21 on a Sapphire Rapids guest (VM.info prints more sections around it). */
    private static final String X86 = "---------------  S Y S T E M  ---------------\n"
            + "OS:\nDISTRIB_ID=Ubuntu\n"
            + "CPU: total 4 (initial active 4) (4 cores per cpu, 1 threads per core) family 6 model 207 stepping 2 microcode 0x1, "
            + "cx8, cmov, fxsr, mmx, 3dnowpref, sse, sse2, sse3, ssse3, sse4.1, sse4.2, popcnt, lzcnt, tsc, tscinvbit, avx, avx2, aes, "
            + "erms, clmul, bmi1, bmi2, rtm, adx, avx512f, avx512dq, avx512cd, avx512bw, avx512vl, sha, fma, vzeroupper, "
            + "avx512_vpopcntdq, avx512_vpclmulqdq, avx512_vaes, avx512_vnni, clflush, clflushopt, clwb, avx512_vbmi2, avx512_vbmi, "
            + "hv, serialize, rdtscp, rdpid, fsrm, gfni, avx512_bitalg, f16c, avx512_ifma\n"
            + "CPU Model and flags from /proc/cpuinfo:\nmodel name\t: Intel(R) Xeon(R) Processor @ 2.10GHz\n";

    /** HotSpot on Apple silicon: no family / model line, HotSpot's own feature names. */
    private static final String ARM = "CPU: total 10 (initial active 10) 0x61:0x0:0x1b588bb3:0, fp, simd, crc32, lse, sha1, sha256, "
            + "sha512, sha3, aes, pmull, paca, sb\n";

    @Test
    public void x86_SignatureAndInstructionSetsInTheDotNetOrder() {
        JvmCpuInfo info = JvmCpuInfo.parse(X86);
        assertEquals("Family 6 (0x6), Model 207 (0xCF), Stepping 2", info.signature());
        assertEquals(Arrays.asList("SSE2", "SSE4.1", "SSE4.2", "POPCNT", "AES-NI", "AVX", "AVX2", "FMA3", "BMI2", "AVX-512F",
                "AVX-512BW", "AVX-512VL"), info.instructionSets(false));
        assertTrue(info.hypervisorBit());
    }

    @Test
    public void arm_HotSpotNames() {
        JvmCpuInfo info = JvmCpuInfo.parse(ARM);
        assertNull(info.signature());
        assertEquals(Arrays.asList("NEON (AdvSIMD)", "ARMv8 AES", "ARMv8 SHA-256", "ARMv8 CRC32"), info.instructionSets(true));
        assertFalse(info.hypervisorBit());
    }

    @Test
    public void withoutTheLine_NothingIsKnown() {
        for (String text : new String[] {null, "", "VM.info is not available"}) {
            JvmCpuInfo info = JvmCpuInfo.parse(text);
            assertNull(info.signature());
            assertEquals(Collections.emptyList(), info.instructionSets(false));
            assertEquals(Collections.emptyList(), info.instructionSets(true));
            assertFalse(info.hypervisorBit());
        }
    }

    @Test
    public void thisJvm_ReadsItsOwnLine() {
        // On HotSpot the diagnostic command answers; other JVMs may not have it, which leaves the lists empty.
        JvmCpuInfo info = JvmCpuInfo.get();
        String arch = System.getProperty("os.arch", "");
        if (System.getProperty("java.vm.name", "").contains("HotSpot") || System.getProperty("java.vm.name", "").contains("OpenJDK")) {
            if (arch.equals("amd64") || arch.equals("x86_64")) {
                assertTrue(info.instructionSets(false).contains("SSE2"));
            } else if (arch.equals("aarch64")) {
                assertTrue(info.instructionSets(true).contains("NEON (AdvSIMD)"));
            }
        }
    }
}
