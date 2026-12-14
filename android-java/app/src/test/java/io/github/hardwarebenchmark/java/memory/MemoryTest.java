package io.github.hardwarebenchmark.java.memory;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertNotNull;
import static org.junit.Assert.assertNull;
import static org.junit.Assert.assertTrue;

import io.github.hardwarebenchmark.java.core.BenchmarkTest;
import io.github.hardwarebenchmark.java.core.CacheSizes;
import io.github.hardwarebenchmark.java.core.CancellationToken;
import io.github.hardwarebenchmark.java.core.EngineEnvironment;
import io.github.hardwarebenchmark.java.core.ExecutionProfile;
import io.github.hardwarebenchmark.java.core.Kernel;
import io.github.hardwarebenchmark.java.core.TestEnvironments;
import io.github.hardwarebenchmark.java.core.TestOutcome;
import io.github.hardwarebenchmark.java.core.TestResult;
import io.github.hardwarebenchmark.java.core.ValidationStatus;
import java.util.Arrays;
import java.util.HashSet;
import java.util.List;
import java.util.Set;
import org.junit.Test;

public class MemoryTest {
    private static final CacheSizes PHONE_CACHES = new CacheSizes(64L << 10, 2L << 20, 12L << 20);

    @Test
    public void expectedSumMatchesBruteForce() {
        for (long words : new long[] {0, 1, 2, 3, 16, 17, 1000, 123457}) {
            for (long add : new long[] {0, 1, 7, -3}) {
                long sum = 0;
                for (long i = 0; i < words; i++) {
                    sum += (i * WordPattern.K) + add;
                }
                assertEquals(words + "/" + add, sum, WordPattern.expectedSum(words, add));
            }
        }
        long[] data = new long[4096];
        WordPattern.writePass(data, 5);
        assertEquals(WordPattern.expectedSum(4096, 5), WordPattern.scalarSum(data));
        assertEquals(WordPattern.expectedSum(4096, 5) * 3, WordPattern.readPasses(data, 3));
        assertEquals(3 * WordPattern.K + 5, data[3]);
    }

    @Test
    public void bandwidthKernelsValidate() {
        Kernel[] kernels = {new MemoryKernels.Read(1 << 20), new MemoryKernels.Write(1 << 20), new MemoryKernels.Copy(1 << 20),
            new MemoryKernels.RandomRead(1 << 20), new MemoryKernels.Latency(1 << 20, CancellationToken.NONE),
            new MemoryKernels.ManagedAllocation(), new IntegrityKernel(1 << 20, CancellationToken.NONE)};
        for (Kernel kernel : kernels) {
            String name = kernel.getClass().getSimpleName();
            long one = kernel.execute(1, CancellationToken.NONE);
            assertTrue(name, kernel.validateChecksum(one, 1).status != ValidationStatus.Failed);
            long two = kernel.execute(2, CancellationToken.NONE);
            assertTrue(name, kernel.validateChecksum(two, 2).status != ValidationStatus.Failed);
            assertEquals(name + ": " + kernel.validateOutput().message, ValidationStatus.Passed, kernel.validateOutput().status);
            kernel.close();
        }
    }

    @Test
    public void knownAnswerKernelsPass() {
        MemoryKernels.Read read = new MemoryKernels.Read(1 << 20);
        assertEquals(ValidationStatus.Passed, read.validateChecksum(read.execute(1, CancellationToken.NONE), 1).status);
        MemoryKernels.RandomRead random = new MemoryKernels.RandomRead(3 << 20);
        assertEquals(ValidationStatus.Passed, random.validateChecksum(random.execute(1, CancellationToken.NONE), 1).status);
        MemoryKernels.ManagedAllocation allocation = new MemoryKernels.ManagedAllocation();
        assertEquals(ValidationStatus.Passed, allocation.validateChecksum(allocation.execute(1, CancellationToken.NONE), 1).status);
    }

    @Test
    public void pointerChainIsOneCycleThroughEverySlot() {
        PointerChain chain = new PointerChain(64 * 1024, 7, CancellationToken.NONE);
        assertEquals(1024, chain.slots);
        // A single cycle returns to the start after exactly `slots` hops and not before (checked every 16 hops).
        int p = chain.start;
        for (int i = 16; i < 1024; i += 16) {
            p = chain.chase(p, 16);
            assertTrue(p != chain.start);
        }
        assertEquals(chain.start, chain.chase(p, 16));
        assertEquals(ValidationStatus.Passed, chain.validate(chain.start).status);
        assertEquals(ValidationStatus.Failed, chain.validate(3).status);
    }

    @Test
    public void integrityDetectsCorruption() {
        IntegrityKernel kernel = new IntegrityKernel(1 << 16, CancellationToken.NONE);
        assertEquals(0, kernel.runPattern(IntegrityKernel.Pattern.WalkingOnes));
        assertEquals(7, IntegrityKernel.PATTERN_COUNT);
        assertEquals("Address,AddressInverted,Checkerboard,CheckerboardInverted,WalkingOnes,WalkingZeros,Scrambled", IntegrityKernel.patternNames());
        assertEquals(ValidationStatus.Failed, kernel.validateChecksum(3, 1).status);
    }

    @Test
    public void planFollowsTheDotNetRulesPlusTheJavaHeap() {
        ExecutionProfile profile = ExecutionProfile.STANDARD;
        EngineEnvironment rich = TestEnvironments.mobile(6L << 30, PHONE_CACHES, null);
        MemoryPlan capped = MemoryPlan.create(rich, profile, -1);
        assertEquals(512L << 20, capped.budgetBytes);
        assertEquals("mobile cap", capped.budgetSource);
        assertEquals(256L << 20, capped.dramWorkingSetBytes);
        assertNull(capped.cacheWarning);
        assertEquals(256L << 20, capped.sweepMaxBytes);

        MemoryPlan heap = MemoryPlan.create(rich, profile, 400L << 20);
        assertEquals(240L << 20, heap.budgetBytes);
        assertEquals("60 % of free Java heap", heap.budgetSource);
        assertEquals(240L << 20, heap.dramWorkingSetBytes);

        MemoryPlan poor = MemoryPlan.create(TestEnvironments.mobile(200L << 20, CacheSizes.UNKNOWN, null), profile, -1);
        assertEquals(48L << 20, poor.budgetBytes);
        assertFalse(poor.isSufficient());
        assertNotNull(poor.cacheWarning);

        MemoryPlan bigCache = MemoryPlan.create(TestEnvironments.mobile(6L << 30, new CacheSizes(null, null, 96L << 20), null), profile, 200L << 20);
        assertTrue(bigCache.cacheWarning, bigCache.cacheWarning.startsWith("The memory budget (120 MiB) is less than twice"));
    }

    @Test
    public void sweepSizesArePowersOfTwoAndOneAndAHalf() {
        assertEquals(Arrays.asList(4096L, 6144L, 8192L, 12288L, 16384L, 24576L, 32768L, 49152L, 65536L), MemorySweepTest.sizes(65536));
        assertEquals("1.5 MiB", MemorySweepTest.formatSize(3L << 19));
        assertEquals("6 KiB", MemorySweepTest.formatSize(6144));
        assertEquals(4, MemorySweepTest.cacheLevelTargets(PHONE_CACHES, 256L << 20).size());
    }

    @Test
    public void catalogRunsEveryTestAtSmallSize() throws Exception {
        ExecutionProfile profile = ExecutionProfile.forTests(3);
        EngineEnvironment environment = TestEnvironments.mobile(256L << 20, PHONE_CACHES, null);
        List<BenchmarkTest> tests = MemoryTestCatalog.create(profile, environment);
        Set<String> ids = new HashSet<>();
        for (BenchmarkTest test : tests) {
            assertTrue(ids.add(test.definition().id));
            if (!test.checkAvailability(environment).supported) {
                assertEquals("mem.alloc.native", test.definition().id);
                continue;
            }
            TestResult result = test.run(TestEnvironments.context(profile, environment));
            assertEquals(test.definition().id, TestOutcome.Completed, result.outcome);
            assertEquals(test.definition().id + ": " + result.validationMessage, ValidationStatus.Passed, result.validation);
            assertTrue(test.definition().id, result.value() > 0);
        }
        assertTrue(ids.containsAll(Arrays.asList("mem.read.st", "mem.read.mt", "mem.write.mt", "mem.copy.mt", "mem.latency",
                "mem.random.mt", "mem.sweep.latency", "mem.sweep.bandwidth", "mem.alloc.managed", "mem.integrity")));
    }
}
