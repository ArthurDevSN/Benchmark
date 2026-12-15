package io.github.hardwarebenchmark.java.storage;

import io.github.hardwarebenchmark.java.core.DataSeries;
import io.github.hardwarebenchmark.java.core.EngineEnvironment;
import io.github.hardwarebenchmark.java.core.ExecutionProfile;
import io.github.hardwarebenchmark.java.core.Fmt;
import io.github.hardwarebenchmark.java.core.KernelValidation;
import io.github.hardwarebenchmark.java.core.SampleStatistics;
import io.github.hardwarebenchmark.java.core.SecondaryMetric;
import io.github.hardwarebenchmark.java.core.TestContext;
import io.github.hardwarebenchmark.java.core.TestDefinition;
import java.util.ArrayList;
import java.util.Collections;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

/** Sequential throughput for block sizes from 4 KiB to 4 MiB at queue depth 4 (read, or write in deep analysis). */
public final class BlockSizeSweepTest extends StorageTestBase {
    private static final int[] BLOCK_SIZES = {4 << 10, 16 << 10, 64 << 10, 256 << 10, 1 << 20, 4 << 20};
    private static final int QUEUE_DEPTH = 4;
    private final IoPattern.Direction direction;

    public BlockSizeSweepTest(TestDefinition definition, StorageSession session, IoPattern.Direction direction, double budgetShare) {
        super(definition, session, direction == IoPattern.Direction.Write ? budgetShare : 0);
        this.direction = direction;
    }

    @Override
    public double estimateSeconds(ExecutionProfile profile, EngineEnvironment environment) {
        return BLOCK_SIZES.length * ((profile.storageRandomIterationSeconds * 0.75) + 0.15);
    }

    @Override
    protected Outcome measure(TestContext context, long writeGrant) throws Exception {
        StorageSession.DataFile file = session.dataFile(context.token);
        double chunk = context.profile.storageRandomIterationSeconds / 4;
        boolean isWrite = direction == IoPattern.Direction.Write;
        long perSizeLimit = isWrite ? writeGrant / BLOCK_SIZES.length : Long.MAX_VALUE;
        List<double[]> points = new ArrayList<>();
        List<SecondaryMetric> metrics = new ArrayList<>();
        KernelValidation validation = KernelValidation.NOT_RUN;
        long written = 0;
        double[] lastChunk = new double[0];
        long seed = seedOf(definition.id);

        for (int s = 0; s < BLOCK_SIZES.length; s++) {
            int block = BLOCK_SIZES[s];
            if (block > file.length || block > session.patternBytes) {
                continue;
            }
            try (IoRunner runner = new IoRunner(session, file, new IoPattern(direction, IoPattern.Access.Sequential, block, QUEUE_DEPTH))) {
                long chunkLimit = perSizeLimit == Long.MAX_VALUE ? Long.MAX_VALUE : perSizeLimit / 4;
                if (!file.bypassesCache() && !isWrite) {
                    session.io.dropCache(file.handle);
                }
                IoRunner.Measurement warm = runner.run(0.1, chunkLimit, seed, context.token);
                written += isWrite ? warm.bytes : 0;
                double[] values = new double[3];
                for (int c = 0; c < values.length; c++) {
                    IoRunner.Measurement m = runner.run(chunk, chunkLimit, seed + c, context.token);
                    written += isWrite ? m.bytes : 0;
                    values[c] = m.megabytesPerSecond();
                    if (m.dataErrors > 0) {
                        validation = KernelValidation.combine(validation,
                                KernelValidation.failed("Unexpected data read back with " + Fmt.sizeLabel(block) + " blocks."));
                    }
                }
                double median = SampleStatistics.compute(values).median;
                points.add(new double[] {block / 1024.0, median});
                metrics.add(new SecondaryMetric("block." + (block >> 10) + "k", Fmt.sizeLabel(block) + " blocks", median, "MB/s"));
                lastChunk = values;
            }
            context.progress.accept((s + 1.0) / BLOCK_SIZES.length);
        }

        validation = KernelValidation.combine(validation, session.verifyDataFile(file, 32, StorageSession.ALIGNMENT, seed));
        double peak = 0;
        double peakBlock = 0;
        for (double[] point : points) {
            if (point[1] > peak) {
                peak = point[1];
                peakBlock = point[0];
            }
        }
        List<String> warnings = new ArrayList<>();
        if (!file.bypassesCache()) {
            warnings.add("The OS cache could not be bypassed: results may include cached data.");
        }
        StringBuilder last = new StringBuilder();
        for (double value : lastChunk) {
            last.append(last.length() == 0 ? "" : ";").append(Fmt.f(value, 1));
        }
        Map<String, String> info = new LinkedHashMap<>();
        info.put("cacheBypass", file.mode().describe());
        info.put("fileSizeBytes", Long.toString(file.length));
        info.put("bytesWritten", Long.toString(written));
        info.put("peakBlockKiB", points.isEmpty() ? "0" : Fmt.f(peakBlock, 0));
        info.put("lastBlockSamples", last.toString());
        StringBuilder sizes = new StringBuilder();
        for (int block : BLOCK_SIZES) {
            sizes.append(sizes.length() == 0 ? "" : ",").append(block >> 10);
        }
        Map<String, String> parameters = new LinkedHashMap<>();
        parameters.put("direction", direction.name());
        parameters.put("queueDepth", Integer.toString(QUEUE_DEPTH));
        parameters.put("blockSizes", sizes.toString());
        parameters.put("fileSizeMiB", Long.toString(file.length >> 20));
        List<DataSeries> series = Collections.singletonList(new DataSeries("blocksweep", "Throughput vs. block size", "KiB", "MB/s", points));
        return new Outcome(build(new double[] {peak}, validation, metrics, parameters, info, warnings, false, QUEUE_DEPTH, series), written);
    }
}
