package io.github.hardwarebenchmark.java.storage;

import io.github.hardwarebenchmark.java.core.EngineEnvironment;
import io.github.hardwarebenchmark.java.core.ExecutionProfile;
import io.github.hardwarebenchmark.java.core.KernelValidation;
import io.github.hardwarebenchmark.java.core.SecondaryMetric;
import io.github.hardwarebenchmark.java.core.TestContext;
import io.github.hardwarebenchmark.java.core.TestDefinition;
import io.github.hardwarebenchmark.java.core.TestOutcome;
import io.github.hardwarebenchmark.java.core.TestResult;
import java.io.File;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.util.ArrayList;
import java.util.Collections;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

/** A large file written through the normal buffered path and flushed to the device, like a file copy (Extended mode). */
public final class LargeFileWriteTest extends StorageTestBase {
    private static final int BLOCK = 1 << 20;

    public LargeFileWriteTest(TestDefinition definition, StorageSession session, double budgetShare) {
        super(definition, session, budgetShare);
    }

    @Override
    public double estimateSeconds(ExecutionProfile profile, EngineEnvironment environment) {
        return (2 * session.fileSizeBytes / 300e6) + 0.2;
    }

    @Override
    protected Outcome measure(TestContext context, long writeGrant) throws Exception {
        final int iterations = 2;
        long size = Math.min(session.fileSizeBytes, writeGrant / iterations) / BLOCK * BLOCK;
        ByteBuffer pattern = session.pattern().buffer.duplicate().order(ByteOrder.LITTLE_ENDIAN);
        List<Double> rates = new ArrayList<>();
        long written = 0;
        KernelValidation validation = KernelValidation.NOT_RUN;
        for (int i = 0; i < iterations && size >= BLOCK; i++) {
            File path = session.newFilePath("-l");
            try {
                long start = System.nanoTime();
                try (IoHandle handle = session.io.createNew(path, false)) {
                    for (long offset = 0; offset < size; offset += BLOCK) {
                        context.token.throwIfCancellationRequested();
                        handle.write(IoBuffer.window(pattern, (int) (offset % session.patternBytes), BLOCK), offset);
                        written += BLOCK;
                    }
                    handle.sync();
                }
                rates.add(size / ((System.nanoTime() - start) / 1e9) / 1e6);
                validation = KernelValidation.combine(validation, path.length() == size
                        ? KernelValidation.PASSED
                        : KernelValidation.failed("The written file has an unexpected length."));
            } finally {
                session.deleteFile(path);
            }
            context.progress.accept((i + 1.0) / iterations);
        }
        if (rates.isEmpty()) {
            return new Outcome(TestResult.notExecuted(definition, TestOutcome.Skipped, "The storage write budget is too small for this test."), written);
        }
        Map<String, String> info = new LinkedHashMap<>();
        info.put("fileBytes", Long.toString(size));
        info.put("bytesWritten", Long.toString(written));
        Map<String, String> parameters = new LinkedHashMap<>();
        parameters.put("blockBytes", Integer.toString(BLOCK));
        parameters.put("path", "buffered + flush");
        parameters.put("fileSizeMiB", Long.toString(size >> 20));
        return new Outcome(build(toArray(rates), validation, Collections.<SecondaryMetric>emptyList(), parameters, info, new ArrayList<>(), false, 1, null), written);
    }
}
