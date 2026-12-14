package io.github.hardwarebenchmark.java.storage;

import io.github.hardwarebenchmark.java.core.EngineEnvironment;
import io.github.hardwarebenchmark.java.core.ExecutionProfile;
import io.github.hardwarebenchmark.java.core.KernelValidation;
import io.github.hardwarebenchmark.java.core.SecondaryMetric;
import io.github.hardwarebenchmark.java.core.TestContext;
import io.github.hardwarebenchmark.java.core.TestDefinition;
import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

/**
 * Influence of the operating system cache: reads the test file through the normal (buffered) path, first "cold"
 * (the file was written with O_DIRECT, so it is not cached), then three times "warm" (usually served from RAM).
 */
public final class CacheInfluenceTest extends StorageTestBase {
    private static final int BLOCK = 1 << 20;

    public CacheInfluenceTest(TestDefinition definition, StorageSession session) {
        super(definition, session, 0);
    }

    @Override
    public double estimateSeconds(ExecutionProfile profile, EngineEnvironment environment) {
        return (session.fileSizeBytes / 500e6) + (3 * session.fileSizeBytes / 5e9) + 0.2;
    }

    @Override
    protected Outcome measure(TestContext context, long writeGrant) throws Exception {
        StorageSession.DataFile file = session.dataFile(context.token);
        double cold;
        List<Double> warm = new ArrayList<>();
        boolean dropped;
        try (IoBuffer buffer = session.io.allocate(BLOCK); IoHandle handle = session.io.open(file.path, false, false)) {
            dropped = session.io.dropCache(handle);
            cold = pass(handle, buffer, file.length, context);
            context.progress.accept(0.4);
            for (int i = 0; i < 3; i++) {
                warm.add(pass(handle, buffer, file.length, context));
                context.progress.accept(0.4 + (0.2 * (i + 1)));
            }
            // Leave nothing cached behind for the following tests (where the platform allows it).
            session.io.dropCache(handle);
        }
        KernelValidation validation = session.verifyDataFile(file, 16, StorageSession.ALIGNMENT, seedOf(definition.id));
        double warmMedian = median(warm);
        List<SecondaryMetric> metrics = new ArrayList<>();
        metrics.add(new SecondaryMetric("cold", "First read (cache dropped where possible)", cold, "MB/s"));
        metrics.add(new SecondaryMetric("ratio", "Cached / first read", cold > 0 ? warmMedian / cold : 0, "×"));
        List<String> warnings = new ArrayList<>();
        warnings.add("Informational: the warm figure measures the operating system cache in RAM, not the storage device.");
        if (!dropped && !file.bypassesCache()) {
            warnings.add("The cache could not be dropped before the first read: it may already be partially cached.");
        }
        Map<String, String> info = new LinkedHashMap<>();
        info.put("cacheDropped", dropped ? "true" : "false");
        info.put("fileSizeBytes", Long.toString(file.length));
        Map<String, String> parameters = new LinkedHashMap<>();
        parameters.put("blockBytes", Integer.toString(BLOCK));
        parameters.put("fileSizeMiB", Long.toString(file.length >> 20));
        return new Outcome(build(toArray(warm), validation, metrics, parameters, info, warnings, false, 1, null), 0);
    }

    private static double pass(IoHandle handle, IoBuffer buffer, long length, TestContext context) throws Exception {
        long start = System.nanoTime();
        long total = 0;
        for (long offset = 0; offset < length; offset += BLOCK) {
            context.token.throwIfCancellationRequested();
            total += handle.read(IoBuffer.window(buffer.buffer, 0, BLOCK), offset);
        }
        return total / ((System.nanoTime() - start) / 1e9) / 1e6;
    }
}
