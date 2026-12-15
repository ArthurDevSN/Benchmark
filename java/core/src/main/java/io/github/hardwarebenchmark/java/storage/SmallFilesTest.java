package io.github.hardwarebenchmark.java.storage;

import io.github.hardwarebenchmark.java.core.EngineEnvironment;
import io.github.hardwarebenchmark.java.core.ExecutionProfile;
import io.github.hardwarebenchmark.java.core.KernelValidation;
import io.github.hardwarebenchmark.java.core.SecondaryMetric;
import io.github.hardwarebenchmark.java.core.TestContext;
import io.github.hardwarebenchmark.java.core.TestDefinition;
import java.io.File;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

/**
 * Small file workload: creates 4 KiB files with synchronous writes (durable), reads them back bypassing the cache
 * where possible, then deletes them. Primary value: durable file creations per second.
 */
public final class SmallFilesTest extends StorageTestBase {
    public static final int FILE_BYTES = 4096;
    public static final int MAX_FILES_PER_ITERATION = 2000;

    public SmallFilesTest(TestDefinition definition, StorageSession session, double budgetShare) {
        super(definition, session, budgetShare);
    }

    @Override
    public double estimateSeconds(ExecutionProfile profile, EngineEnvironment environment) {
        return profile.storageIterations * profile.storageRandomIterationSeconds * 1.3;
    }

    @Override
    protected Outcome measure(TestContext context, long writeGrant) throws Exception {
        ExecutionProfile profile = context.profile;
        int iterations = profile.storageIterations;
        int maxFiles = (int) Math.max(1, Math.min(MAX_FILES_PER_ITERATION, writeGrant / iterations / FILE_BYTES));
        ByteBuffer pattern = session.pattern().buffer.duplicate().order(ByteOrder.LITTLE_ENDIAN);
        ByteBuffer expected = session.pattern().buffer.duplicate().order(ByteOrder.LITTLE_ENDIAN);
        List<Double> createRates = new ArrayList<>();
        List<Double> readRates = new ArrayList<>();
        List<Double> deleteRates = new ArrayList<>();
        KernelValidation validation = KernelValidation.NOT_RUN;
        long written = 0;
        CacheBypassMode bypassUsed = CacheBypassMode.None;
        try (IoBuffer buffer = session.io.allocate(FILE_BYTES)) {
            for (int i = 0; i < iterations; i++) {
                List<File> paths = new ArrayList<>(maxFiles);
                try {
                    long deadline = System.nanoTime() + (long) (profile.storageRandomIterationSeconds * 1e9);
                    long start = System.nanoTime();
                    while (paths.size() < maxFiles && System.nanoTime() < deadline) {
                        context.token.throwIfCancellationRequested();
                        File path = session.newFilePath("-s");
                        paths.add(path);
                        try (IoHandle handle = session.io.createNewSynchronous(path)) {
                            int offset = (int) ((paths.size() * (long) FILE_BYTES) % session.patternBytes);
                            handle.write(IoBuffer.window(pattern, offset, FILE_BYTES), 0);
                        }
                        written += FILE_BYTES;
                    }
                    createRates.add(paths.size() / ((System.nanoTime() - start) / 1e9));

                    start = System.nanoTime();
                    for (int f = 0; f < paths.size(); f++) {
                        context.token.throwIfCancellationRequested();
                        try (IoHandle handle = session.io.open(paths.get(f), false, true)) {
                            bypassUsed = handle.mode;
                            int read = handle.read(IoBuffer.window(buffer.buffer, 0, FILE_BYTES), 0);
                            IoBuffer.window(buffer.buffer, 0, FILE_BYTES);
                            int offset = (int) (((f + 1) * (long) FILE_BYTES) % session.patternBytes);
                            if (read != FILE_BYTES || !buffer.buffer.equals(IoBuffer.window(expected, offset, FILE_BYTES))) {
                                validation = KernelValidation.combine(validation, KernelValidation.failed("A small file was read back with unexpected content."));
                            }
                        }
                    }
                    readRates.add(paths.size() / ((System.nanoTime() - start) / 1e9));

                    int count = paths.size();
                    start = System.nanoTime();
                    for (int f = paths.size() - 1; f >= 0; f--) {
                        session.deleteFile(paths.get(f));
                        paths.remove(f);
                    }
                    deleteRates.add(count / ((System.nanoTime() - start) / 1e9));
                } finally {
                    for (File path : paths) {
                        session.deleteFile(path);
                    }
                }
                context.progress.accept((i + 1.0) / iterations);
            }
        }

        validation = KernelValidation.combine(validation, KernelValidation.PASSED);
        List<SecondaryMetric> metrics = new ArrayList<>();
        metrics.add(new SecondaryMetric("read", "Read (files/s)", median(readRates), "files/s"));
        metrics.add(new SecondaryMetric("delete", "Delete (files/s)", median(deleteRates), "files/s"));
        List<String> warnings = new ArrayList<>();
        if (bypassUsed == CacheBypassMode.None) {
            warnings.add("Small file reads could not bypass the OS cache: the read rate may reflect cached data.");
        }
        Map<String, String> info = new LinkedHashMap<>();
        info.put("maxFilesPerIteration", Integer.toString(maxFiles));
        info.put("readCacheBypass", bypassUsed.describe());
        info.put("bytesWritten", Long.toString(written));
        Map<String, String> parameters = new LinkedHashMap<>();
        parameters.put("fileBytes", Integer.toString(FILE_BYTES));
        parameters.put("writeThrough", "true");
        return new Outcome(build(toArray(createRates), validation, metrics, parameters, info, warnings, false, 1, null), written);
    }
}
