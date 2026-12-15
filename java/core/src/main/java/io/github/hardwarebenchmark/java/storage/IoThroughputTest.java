package io.github.hardwarebenchmark.java.storage;

import io.github.hardwarebenchmark.java.core.EngineEnvironment;
import io.github.hardwarebenchmark.java.core.ExecutionProfile;
import io.github.hardwarebenchmark.java.core.Fmt;
import io.github.hardwarebenchmark.java.core.KernelValidation;
import io.github.hardwarebenchmark.java.core.MetricDirection;
import io.github.hardwarebenchmark.java.core.SecondaryMetric;
import io.github.hardwarebenchmark.java.core.TestContext;
import io.github.hardwarebenchmark.java.core.TestDefinition;
import java.io.IOException;
import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

/**
 * Throughput test on the shared test file: sequential or random, read or write, fixed block size and queue depth.
 * One short warm-up run (discarded) and N timed iterations.
 */
public final class IoThroughputTest extends StorageTestBase {
    private final IoPattern pattern;
    private final boolean primaryIsIops;
    private final boolean includesFileCreation;

    public IoThroughputTest(TestDefinition definition, StorageSession session, IoPattern pattern, double budgetShare, boolean includesFileCreation) {
        super(definition, session, pattern.isWrite() ? budgetShare : 0);
        this.pattern = pattern;
        primaryIsIops = definition.unit.equals("IOPS");
        this.includesFileCreation = includesFileCreation;
    }

    @Override
    public double estimateSeconds(ExecutionProfile profile, EngineEnvironment environment) {
        double seconds = (profile.storageIterations + 0.25) * profile.storageRandomIterationSeconds;
        if (includesFileCreation) {
            seconds += session.fileSizeBytes / 400e6;
        }
        return seconds + 0.2;
    }

    @Override
    protected Outcome measure(TestContext context, long writeGrant) throws Exception {
        ExecutionProfile profile = context.profile;
        StorageSession.DataFile file = session.dataFile(context.token);
        int iterations = profile.storageIterations;
        double duration = profile.storageRandomIterationSeconds;
        double warmUp = Math.max(0.2, duration / 4);
        boolean isWrite = pattern.isWrite();
        long perIterationLimit = isWrite ? (long) (writeGrant * 0.9 / iterations) : Long.MAX_VALUE;
        long warmLimit = isWrite ? writeGrant - (perIterationLimit * iterations) : Long.MAX_VALUE;
        long seed = seedOf(definition.id);
        long written = 0;
        List<Double> samples = new ArrayList<>(iterations);
        List<Double> secondary = new ArrayList<>(iterations);
        LatencyHistogram latency = new LatencyHistogram();
        long errors = 0;
        long bytes = 0;
        boolean budgetLimited = false;

        try (IoRunner runner = new IoRunner(session, file, pattern)) {
            if (!file.bypassesCache() && !isWrite) {
                session.io.dropCache(file.handle);
            }
            IoRunner.Measurement warm = runner.run(warmUp, warmLimit, seed ^ 0xFFFF, context.token);
            written += isWrite ? warm.bytes : 0;
            context.progress.accept(0.1);
            for (int i = 0; i < iterations; i++) {
                if (!file.bypassesCache() && !isWrite) {
                    session.io.dropCache(file.handle);
                }
                IoRunner.Measurement m = runner.run(duration, perIterationLimit, seed + i, context.token);
                if (m.operations == 0) {
                    throw new IOException("No I/O operation completed during the measurement.");
                }
                written += isWrite ? m.bytes : 0;
                samples.add(primaryIsIops ? m.iops() : m.megabytesPerSecond());
                secondary.add(primaryIsIops ? m.megabytesPerSecond() : m.iops());
                latency.add(m.latency);
                errors += m.dataErrors;
                bytes += m.bytes;
                budgetLimited |= m.budgetLimited;
                context.progress.accept(0.1 + (0.85 * (i + 1) / iterations));
            }
        }

        KernelValidation validation = errors > 0
                ? KernelValidation.failed(errors + " block(s) were read back with unexpected content.")
                : session.verifyDataFile(file, 64, StorageSession.ALIGNMENT, seed);
        List<SecondaryMetric> metrics = new ArrayList<>();
        metrics.add(primaryIsIops
                ? new SecondaryMetric("throughput", "Throughput", median(secondary), "MB/s")
                : new SecondaryMetric("iops", "IOPS", median(secondary), "IOPS"));
        metrics.add(new SecondaryMetric("latency.avg", "Average latency", latency.meanNanoseconds() / 1e6, "ms", MetricDirection.LowerIsBetter));
        metrics.add(new SecondaryMetric("latency.p50", "Latency p50", latency.percentile(50) / 1e6, "ms", MetricDirection.LowerIsBetter));
        metrics.add(new SecondaryMetric("latency.p99", "Latency p99", latency.percentile(99) / 1e6, "ms", MetricDirection.LowerIsBetter));
        metrics.add(new SecondaryMetric("latency.p999", "Latency p99.9", latency.percentile(99.9) / 1e6, "ms", MetricDirection.LowerIsBetter));
        metrics.add(new SecondaryMetric("latency.max", "Latency max", latency.maxNanoseconds / 1e6, "ms", MetricDirection.LowerIsBetter));
        metrics.add(new SecondaryMetric("bytes", "Data transferred", bytes, "bytes"));

        List<String> warnings = new ArrayList<>();
        if (!file.bypassesCache()) {
            warnings.add(isWrite
                    ? "The OS cache could not be bypassed: writes are flushed to the device at the end of each iteration. Not scored."
                    : "The OS cache could not be bypassed: results may include cached reads. Not scored.");
        }
        if (budgetLimited) {
            warnings.add("The write budget ended some iterations before their full duration (throughput is still bytes / time).");
        }
        Map<String, String> info = new LinkedHashMap<>();
        info.put("cacheBypass", file.mode().describe());
        info.put("fileSizeBytes", Long.toString(file.length));
        info.put("iterationSeconds", Fmt.f(duration, 3));
        info.put("bytesWritten", Long.toString(written));
        info.put("operations", Long.toString(latency.count));
        info.put("label", pattern.label());
        Map<String, String> parameters = new LinkedHashMap<>();
        parameters.put("access", pattern.access.name());
        parameters.put("direction", pattern.direction.name());
        parameters.put("blockBytes", Integer.toString(pattern.blockSize));
        parameters.put("queueDepth", Integer.toString(pattern.queueDepth));
        parameters.put("fileSizeMiB", Long.toString(file.length >> 20));
        return new Outcome(build(toArray(samples), validation, metrics, parameters, info, warnings, file.bypassesCache(), pattern.queueDepth, null), written);
    }
}
