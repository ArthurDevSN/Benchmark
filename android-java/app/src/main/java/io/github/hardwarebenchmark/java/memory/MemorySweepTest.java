package io.github.hardwarebenchmark.java.memory;

import io.github.hardwarebenchmark.java.core.Availability;
import io.github.hardwarebenchmark.java.core.BenchmarkCategory;
import io.github.hardwarebenchmark.java.core.BenchmarkTest;
import io.github.hardwarebenchmark.java.core.CacheSizes;
import io.github.hardwarebenchmark.java.core.CancellationToken;
import io.github.hardwarebenchmark.java.core.DataSeries;
import io.github.hardwarebenchmark.java.core.EngineEnvironment;
import io.github.hardwarebenchmark.java.core.ExecutionProfile;
import io.github.hardwarebenchmark.java.core.Fmt;
import io.github.hardwarebenchmark.java.core.KernelValidation;
import io.github.hardwarebenchmark.java.core.MetricDirection;
import io.github.hardwarebenchmark.java.core.SampleStatistics;
import io.github.hardwarebenchmark.java.core.SecondaryMetric;
import io.github.hardwarebenchmark.java.core.TestContext;
import io.github.hardwarebenchmark.java.core.TestDefinition;
import io.github.hardwarebenchmark.java.core.TestResult;
import io.github.hardwarebenchmark.java.core.ThreadingMode;
import io.github.hardwarebenchmark.java.core.WorkloadClass;
import java.text.DecimalFormat;
import java.text.DecimalFormatSymbols;
import java.util.ArrayList;
import java.util.List;
import java.util.Locale;

/**
 * Cache hierarchy analysis (the .NET MemorySweepTest): latency or read bandwidth from 4 KiB up to the sweep limit
 * (powers of two and 1.5× steps). Informational (not scored).
 */
public final class MemorySweepTest implements BenchmarkTest {
    public enum Kind { Latency, Bandwidth }

    private static final int CHUNKS_PER_POINT = 3;
    private static final long CHAIN_SEED = 0x5EE90C1A1A7E0C1AL;

    private final Kind kind;
    private final MemoryPlan plan;
    private final CacheSizes caches;
    private final TestDefinition definition;

    public MemorySweepTest(Kind kind, MemoryPlan plan, CacheSizes caches) {
        this.kind = kind;
        this.plan = plan;
        this.caches = caches;
        definition = kind == Kind.Latency
                ? new TestDefinition("mem.sweep.latency", BenchmarkCategory.Memory, "Cache and memory latency sweep", "ns",
                        MetricDirection.LowerIsBetter, WorkloadClass.Portable, ThreadingMode.SingleThread, null,
                        "Random pointer chase over buffers from 4 KiB to the sweep limit. Primary value: latency at the largest buffer.")
                : new TestDefinition("mem.sweep.bandwidth", BenchmarkCategory.Memory, "Cache and memory bandwidth sweep", "GB/s",
                        MetricDirection.HigherIsBetter, WorkloadClass.Portable, ThreadingMode.SingleThread, null,
                        "Single-thread sequential reads over buffers from 4 KiB to the sweep limit. Primary value: bandwidth at the largest buffer.");
    }

    @Override
    public TestDefinition definition() {
        return definition;
    }

    public static List<Long> sizes(long maxBytes) {
        List<Long> sizes = new ArrayList<>();
        for (long size = 4096; size <= maxBytes; size *= 2) {
            sizes.add(size);
            if (size * 3 / 2 <= maxBytes) {
                sizes.add(size * 3 / 2);
            }
        }
        return sizes;
    }

    @Override
    public Availability checkAvailability(EngineEnvironment environment) {
        return plan.isSufficient() ? Availability.SUPPORTED : Availability.unsupported(plan.insufficientReason());
    }

    @Override
    public double estimateSeconds(ExecutionProfile profile, EngineEnvironment environment) {
        int points = sizes(plan.sweepMaxBytes).size();
        double chunk = chunkSeconds(profile);
        return (points * ((chunk * (CHUNKS_PER_POINT + 1)) + 0.01)) + (plan.sweepMaxBytes / 1e9);
    }

    private static double chunkSeconds(ExecutionProfile profile) {
        return profile.targetIterationSeconds / 10;
    }

    @Override
    public TestResult run(TestContext context) {
        long begin = System.nanoTime();
        List<Long> sizes = sizes(plan.sweepMaxBytes);
        double chunk = chunkSeconds(context.profile);
        List<double[]> points = new ArrayList<>(sizes.size());
        double[] lastSamples = new double[0];
        KernelValidation validation = KernelValidation.NOT_RUN;
        for (int i = 0; i < sizes.size(); i++) {
            context.token.throwIfCancellationRequested();
            long size = sizes.get(i);
            Object[] measured = kind == Kind.Latency ? measureLatency(size, chunk, context.token) : measureBandwidth(size, chunk);
            double[] samples = (double[]) measured[0];
            validation = KernelValidation.combine(validation, (KernelValidation) measured[1]);
            points.add(new double[] {size / 1024.0, SampleStatistics.compute(samples).median});
            lastSamples = samples;
            context.progress.accept((i + 1.0) / sizes.size());
        }

        TestResult result = new TestResult(definition);
        result.threads = 1;
        result.setSamples(lastSamples);
        result.setValidation(validation);
        long largest = sizes.get(sizes.size() - 1);
        for (Object[] target : cacheLevelTargets(caches, largest)) {
            int index = sizes.size() - 1;
            long bytes = (Long) target[2];
            while (index > 0 && sizes.get(index) > bytes) {
                index--;
            }
            if (sizes.get(index) <= bytes) {
                result.secondaryMetrics.add(new SecondaryMetric("level." + target[0], target[1] + " (" + formatSize(sizes.get(index)) + ")",
                        points.get(index)[1], definition.unit, definition.direction));
            }
        }
        if (plan.lastLevelCacheBytes != null && largest < plan.lastLevelCacheBytes * 2) {
            result.warnings.add("The sweep limit does not exceed twice the last-level cache: the largest points may still be served by caches.");
        }
        result.series.add(new DataSeries(kind == Kind.Latency ? "latency" : "bandwidth",
                kind == Kind.Latency ? "Latency vs. buffer size" : "Read bandwidth vs. buffer size", "KiB", definition.unit, points));
        result.info.put("points", Integer.toString(sizes.size()));
        result.info.put("maxBytes", Long.toString(largest));
        result.info.put("chunkSeconds", Fmt.f(chunk, 3));
        result.info.put("loadBits", Integer.toString(WordPattern.LOAD_BITS));
        result.durationSeconds = (System.nanoTime() - begin) / 1e9;
        return result;
    }

    private static Object[] measureLatency(long size, double chunk, CancellationToken token) {
        PointerChain chain = new PointerChain(size, CHAIN_SEED, token);
        int position = chain.start;
        // Warm-up: one full cycle (loads the buffer into the caches it fits in), bounded for large buffers.
        position = chain.chase(position, roundUp16(Math.min(chain.slots, 1 << 20)));
        long hops = 4096;
        double seconds;
        while (true) {
            long start = System.nanoTime();
            position = chain.chase(position, hops);
            seconds = (System.nanoTime() - start) / 1e9;
            if (seconds >= chunk / 8 || hops >= 1L << 34) {
                break;
            }
            hops *= 4;
        }
        long chunkHops = roundUp16((long) Math.ceil(hops * chunk / Math.max(seconds, 1e-9)));
        double[] samples = new double[CHUNKS_PER_POINT];
        for (int c = 0; c < CHUNKS_PER_POINT; c++) {
            token.throwIfCancellationRequested();
            long start = System.nanoTime();
            position = chain.chase(position, chunkHops);
            samples[c] = (System.nanoTime() - start) / 1e9 / chunkHops * 1e9;
        }
        return new Object[] {samples, chain.validate(position)};
    }

    private static Object[] measureBandwidth(long size, double chunk) {
        long bytes = WordPattern.alignBytes(size);
        long[] data = WordPattern.allocateWords(bytes);
        WordPattern.writePass(data, 0);
        long expected = WordPattern.expectedSum(data.length);
        KernelValidation[] validation = {KernelValidation.NOT_RUN};
        String failure = "Read data mismatch at buffer size " + size + " bytes.";
        check(validation, WordPattern.readPasses(data, 1), expected, 1, failure);
        long passes = 1;
        double seconds;
        while (true) {
            long start = System.nanoTime();
            long sum = WordPattern.readPasses(data, passes);
            seconds = (System.nanoTime() - start) / 1e9;
            check(validation, sum, expected, passes, failure);
            if (seconds >= chunk / 8 || passes >= 1L << 34) {
                break;
            }
            passes *= 4;
        }
        long chunkPasses = Math.max(1, (long) Math.ceil(passes * chunk / Math.max(seconds, 1e-9)));
        double[] samples = new double[CHUNKS_PER_POINT];
        for (int c = 0; c < CHUNKS_PER_POINT; c++) {
            long start = System.nanoTime();
            long sum = WordPattern.readPasses(data, chunkPasses);
            double elapsed = (System.nanoTime() - start) / 1e9;
            check(validation, sum, expected, chunkPasses, failure);
            samples[c] = chunkPasses * (double) bytes / elapsed / 1e9;
        }
        return new Object[] {samples, validation[0]};
    }

    private static void check(KernelValidation[] validation, long sum, long expected, long passes, String failure) {
        validation[0] = KernelValidation.combine(validation[0],
                sum == expected * passes ? KernelValidation.PASSED : KernelValidation.failed(failure));
    }

    /** Buffer sizes that should be served by each cache level: half of the level's capacity. {key, label, target}. */
    static List<Object[]> cacheLevelTargets(CacheSizes caches, long largest) {
        List<Object[]> targets = new ArrayList<>();
        if (caches.l1DataBytes != null) {
            targets.add(new Object[] {"l1", "≈ L1", caches.l1DataBytes / 2});
        }
        if (caches.l2Bytes != null && (caches.l1DataBytes == null || caches.l2Bytes >= caches.l1DataBytes * 4)) {
            targets.add(new Object[] {"l2", "≈ L2", caches.l2Bytes / 2});
        }
        if (caches.l3Bytes != null && caches.l3Bytes / 2 <= largest && (caches.l2Bytes == null || caches.l3Bytes >= caches.l2Bytes * 4)) {
            targets.add(new Object[] {"l3", "≈ L3", caches.l3Bytes / 2});
        }
        Long llc = caches.lastLevelBytes();
        if (llc != null && largest >= llc * 4) {
            targets.add(new Object[] {"dram", "≈ DRAM", largest});
        }
        return targets;
    }

    private static long roundUp16(long value) {
        return (value + 15) & ~15L;
    }

    static String formatSize(long bytes) {
        DecimalFormat format = new DecimalFormat("0.#", DecimalFormatSymbols.getInstance(Locale.ROOT));
        return bytes >= 1L << 20 ? format.format(bytes / (double) (1L << 20)) + " MiB" : format.format(bytes / 1024.0) + " KiB";
    }
}
