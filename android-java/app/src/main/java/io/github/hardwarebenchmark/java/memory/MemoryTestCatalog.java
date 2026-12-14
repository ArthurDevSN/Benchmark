package io.github.hardwarebenchmark.java.memory;

import io.github.hardwarebenchmark.java.core.Availability;
import io.github.hardwarebenchmark.java.core.BenchmarkCategory;
import io.github.hardwarebenchmark.java.core.BenchmarkMode;
import io.github.hardwarebenchmark.java.core.BenchmarkTest;
import io.github.hardwarebenchmark.java.core.EngineEnvironment;
import io.github.hardwarebenchmark.java.core.ExecutionProfile;
import io.github.hardwarebenchmark.java.core.KernelRunner;
import io.github.hardwarebenchmark.java.core.KernelSpec;
import io.github.hardwarebenchmark.java.core.KernelTest;
import io.github.hardwarebenchmark.java.core.MetricDirection;
import io.github.hardwarebenchmark.java.core.ScoreKind;
import io.github.hardwarebenchmark.java.core.TestDefinition;
import io.github.hardwarebenchmark.java.core.ThreadingMode;
import io.github.hardwarebenchmark.java.core.UnsupportedTest;
import io.github.hardwarebenchmark.java.core.WorkloadClass;
import java.io.BufferedReader;
import java.io.FileReader;
import java.util.ArrayList;
import java.util.Collections;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.function.Function;

/**
 * The memory test plan, with the .NET ids, units and parameters. Bandwidth, latency and random access buffers are
 * sized to exceed the caches (see {@link MemoryPlan}).
 */
public final class MemoryTestCatalog {
    private static final String WORKING_SET_RULE = "max(256 MiB, 4×LLC) within budget";

    private MemoryTestCatalog() {
    }

    public static MemoryPlan plan(ExecutionProfile profile, EngineEnvironment environment) {
        KernelRunner.collectGarbage();
        return MemoryPlan.create(environment, profile, EngineEnvironment.heapHeadroomBytes());
    }

    public static List<BenchmarkTest> create(ExecutionProfile profile, EngineEnvironment environment) {
        MemoryPlan plan = plan(profile, environment);
        final long workingSet = plan.dramWorkingSetBytes;
        Map<String, String> info = planInfo(plan, environment);
        List<String> warnings = plan.cacheWarning == null ? Collections.<String>emptyList() : Collections.singletonList(plan.cacheWarning);
        Function<EngineEnvironment, Availability> availability = e ->
                plan.isSufficient() ? Availability.SUPPORTED : Availability.unsupported(plan.insufficientReason());

        List<BenchmarkTest> tests = new ArrayList<>();
        tests.add(kernel("mem.read.st", "Memory read bandwidth (single-core)", "GB/s", ThreadingMode.SingleThread, ScoreKind.Memory,
                "Sequential 64-bit loads over a buffer larger than the caches, one thread.",
                c -> new MemoryKernels.Read(workingSet), 1e9, sequential(), info, warnings, availability));
        tests.add(kernel("mem.read.mt", "Memory read bandwidth (multi-core)", "GB/s", ThreadingMode.MultiThread, ScoreKind.Memory,
                "Sequential 64-bit loads, every thread reading its own part of the working set.",
                c -> new MemoryKernels.Read(workingSet / c.workerCount), 1e9, sequential(), info, warnings, availability));
        tests.add(kernel("mem.write.mt", "Memory write bandwidth (multi-core)", "GB/s", ThreadingMode.MultiThread, ScoreKind.Memory,
                "Sequential regular 64-bit stores.",
                c -> new MemoryKernels.Write(workingSet / c.workerCount), 1e9, sequential(), info, warnings, availability));
        tests.add(kernel("mem.copy.mt", "Memory copy throughput (multi-core)", "GB/s", ThreadingMode.MultiThread, ScoreKind.Memory,
                "Bytes copied per second between two buffers (each byte read once and written once).",
                c -> new MemoryKernels.Copy(workingSet / 2 / c.workerCount), 1e9, sequential(), info, warnings, availability));
        KernelTest latency = kernel("mem.latency", "Memory latency (random access)", "ns", ThreadingMode.SingleThread, ScoreKind.Memory,
                "Dependent loads following a random cycle through the working set (includes TLB misses with the default page size).",
                c -> new MemoryKernels.Latency(workingSet, c.token), 1, latencyParameters(), info, warnings, availability,
                MetricDirection.LowerIsBetter, 1e9, 0.5, false);
        tests.add(latency);
        tests.add(kernel("mem.random.mt", "Random access throughput (multi-core)", "Mreads/s", ThreadingMode.MultiThread, ScoreKind.Memory,
                "Independent random 64-bit reads over each thread's part of the working set (memory-level parallelism).",
                c -> new MemoryKernels.RandomRead(workingSet / c.workerCount), 1e6, randomParameters(), info, warnings, availability));

        if (profile.includeDeepAnalysis) {
            tests.add(kernel("mem.write.st", "Memory write bandwidth (single-core)", "GB/s", ThreadingMode.SingleThread, null,
                    "Sequential regular 64-bit stores, one thread.",
                    c -> new MemoryKernels.Write(workingSet), 1e9, sequential(), info, warnings, availability));
            tests.add(kernel("mem.copy.st", "Memory copy throughput (single-core)", "GB/s", ThreadingMode.SingleThread, null,
                    "Bytes copied per second between two buffers, one thread.",
                    c -> new MemoryKernels.Copy(workingSet / 2), 1e9, sequential(), info, warnings, availability));
        }

        tests.add(new MemorySweepTest(MemorySweepTest.Kind.Latency, plan, environment.caches));
        tests.add(new MemorySweepTest(MemorySweepTest.Kind.Bandwidth, plan, environment.caches));

        tests.add(new UnsupportedTest(definition("mem.alloc.native", "Allocation and release (native heap)", "Mallocs/s",
                ThreadingMode.SingleThread, null, "malloc/free pairs of 16 B – 32 KiB blocks with 4096 live blocks.", MetricDirection.HigherIsBetter),
                "Java code cannot call malloc/free directly (this app has no native code); the .NET version measures it."));
        tests.add(kernel("mem.alloc.managed", "Allocation and release (ART GC)", "Mallocs/s", ThreadingMode.SingleThread, null,
                "new byte[n] of 16 B – 32 KiB with 4096 live objects; includes garbage collection cost.",
                c -> new MemoryKernels.ManagedAllocation(), 1e6, allocationParameters(), new LinkedHashMap<>(),
                Collections.<String>emptyList(), null, MetricDirection.HigherIsBetter, null, 0.1, true));

        final long integrityBytes = integrityBytes(profile, plan);
        Map<String, String> integrityInfo = new LinkedHashMap<>(info);
        integrityInfo.put("integrityBytes", Long.toString(integrityBytes));
        integrityInfo.put("patterns", IntegrityKernel.patternNames());
        Map<String, String> integrityParameters = new LinkedHashMap<>();
        integrityParameters.put("patterns", Integer.toString(IntegrityKernel.PATTERN_COUNT));
        tests.add(kernel("mem.integrity", "Memory integrity (application buffer)", "GB/s", ThreadingMode.MultiThread, null,
                "Writes and verifies seven test patterns over memory allocated by the application. Any corrupted word fails the test.",
                c -> new IntegrityKernel(integrityBytes / c.workerCount, c.token), 1e9, integrityParameters, integrityInfo,
                Collections.<String>emptyList(), availability));
        return tests;
    }

    /** Bytes tested by the integrity test in a benchmark run. */
    public static long integrityBytes(ExecutionProfile profile, MemoryPlan plan) {
        if (profile.mode == BenchmarkMode.Quick) {
            return Math.min(plan.budgetBytes, 256L << 20);
        }
        if (profile.mode == BenchmarkMode.Standard) {
            return Math.min(plan.budgetBytes, 512L << 20);
        }
        return plan.budgetBytes;
    }

    private static TestDefinition definition(String id, String name, String unit, ThreadingMode threading, ScoreKind scoreKind,
            String description, MetricDirection direction) {
        return new TestDefinition(id, BenchmarkCategory.Memory, name, unit, direction, WorkloadClass.Portable, threading, scoreKind, description);
    }

    private static KernelTest kernel(String id, String name, String unit, ThreadingMode threading, ScoreKind scoreKind,
            String description, KernelSpec.Factory factory, double divisor, Map<String, String> parameters, Map<String, String> info,
            List<String> warnings, Function<EngineEnvironment, Availability> availability) {
        return kernel(id, name, unit, threading, scoreKind, description, factory, divisor, parameters, info, warnings, availability,
                MetricDirection.HigherIsBetter, null, 0.1, false);
    }

    private static KernelTest kernel(String id, String name, String unit, ThreadingMode threading, ScoreKind scoreKind,
            String description, KernelSpec.Factory factory, double divisor, Map<String, String> parameters, Map<String, String> info,
            List<String> warnings, Function<EngineEnvironment, Availability> availability, MetricDirection direction,
            Double timePerUnitScale, double nominalSeconds, boolean allocatesByDesign) {
        KernelSpec spec = new KernelSpec(factory);
        spec.unitDivisor = divisor;
        spec.timePerUnitScale = timePerUnitScale;
        spec.allocatesByDesign = allocatesByDesign;
        spec.parameters.putAll(parameters);
        spec.info.putAll(info);
        spec.warnings.addAll(warnings);
        return new KernelTest(definition(id, name, unit, threading, scoreKind, description, direction), spec, availability, nominalSeconds);
    }

    private static Map<String, String> sequential() {
        Map<String, String> map = new LinkedHashMap<>();
        map.put("access", "sequential");
        map.put("workingSet", WORKING_SET_RULE);
        return map;
    }

    private static Map<String, String> latencyParameters() {
        Map<String, String> map = new LinkedHashMap<>();
        map.put("access", "random-cycle");
        map.put("slotBytes", Integer.toString(PointerChain.SLOT_BYTES));
        map.put("hopsPerRepetition", Integer.toString(MemoryKernels.Latency.HOPS_PER_REPETITION));
        map.put("workingSet", WORKING_SET_RULE);
        return map;
    }

    private static Map<String, String> randomParameters() {
        Map<String, String> map = new LinkedHashMap<>();
        map.put("access", "random-independent");
        map.put("elementBytes", "8");
        map.put("readsPerRepetition", Integer.toString(MemoryKernels.RandomRead.READS_PER_REPETITION));
        map.put("workingSet", WORKING_SET_RULE);
        return map;
    }

    private static Map<String, String> allocationParameters() {
        Map<String, String> map = new LinkedHashMap<>();
        map.put("liveBlocks", Integer.toString(MemoryKernels.AllocationTrace.LIVE_BLOCKS));
        map.put("maxBlockBytes", Integer.toString(MemoryKernels.AllocationTrace.MAX_BLOCK_BYTES));
        map.put("operationsPerRepetition", Integer.toString(MemoryKernels.AllocationTrace.OPERATIONS_PER_REPETITION));
        return map;
    }

    private static Map<String, String> planInfo(MemoryPlan plan, EngineEnvironment environment) {
        Map<String, String> info = new LinkedHashMap<>();
        info.put("workingSetBytes", Long.toString(plan.dramWorkingSetBytes));
        info.put("budgetBytes", Long.toString(plan.budgetBytes));
        info.put("budgetSource", plan.budgetSource);
        info.put("loadBits", Integer.toString(WordPattern.LOAD_BITS));
        info.put("pageSize", Long.toString(environment.pageSizeBytes));
        info.put("javaHeapLimitBytes", Long.toString(environment.heapLimitBytes));
        if (plan.lastLevelCacheBytes != null) {
            info.put("lastLevelCacheBytes", Long.toString(plan.lastLevelCacheBytes));
        }
        String thp = transparentHugePages();
        if (thp != null) {
            info.put("transparentHugePages", thp);
        }
        return info;
    }

    /** Linux transparent huge page policy (affects TLB behavior of large buffers); often unreadable for apps. */
    private static String transparentHugePages() {
        try (BufferedReader reader = new BufferedReader(new FileReader("/sys/kernel/mm/transparent_hugepage/enabled"))) {
            String text = reader.readLine();
            if (text == null) {
                return null;
            }
            int start = text.indexOf('[');
            int end = text.indexOf(']');
            return start >= 0 && end > start ? text.substring(start + 1, end) : text.trim();
        } catch (Exception e) {
            return null;
        }
    }
}
