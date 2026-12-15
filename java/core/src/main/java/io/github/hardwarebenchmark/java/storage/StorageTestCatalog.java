package io.github.hardwarebenchmark.java.storage;

import io.github.hardwarebenchmark.java.core.BenchmarkCategory;
import io.github.hardwarebenchmark.java.core.BenchmarkTest;
import io.github.hardwarebenchmark.java.core.EngineEnvironment;
import io.github.hardwarebenchmark.java.core.ExecutionProfile;
import io.github.hardwarebenchmark.java.core.MetricDirection;
import io.github.hardwarebenchmark.java.core.ScoreKind;
import io.github.hardwarebenchmark.java.core.TestDefinition;
import io.github.hardwarebenchmark.java.core.ThreadingMode;
import io.github.hardwarebenchmark.java.core.WorkloadClass;
import java.util.ArrayList;
import java.util.Collections;
import java.util.List;
import java.util.function.Consumer;

/**
 * The storage test plan, with the .NET ids, layout (SEQ 1MiB QD8 / RND 4KiB QD32 / RND 4KiB QD1) and write budget
 * shares. Results are only scored when the OS cache is bypassed and the target is not RAM-backed. A queue depth of N
 * means N requests in flight from N threads doing synchronous I/O.
 */
public final class StorageTestCatalog {
    private static final double SEQ_WRITE_SHARE = 0.35;
    private static final double RANDOM_Q32_WRITE_SHARE = 0.25;
    private static final double RANDOM_Q1_WRITE_SHARE = 0.10;
    private static final double SMALL_FILES_SHARE = 0.02;
    private static final double SEQ_Q1_WRITE_SHARE = 0.08;
    private static final double SWEEP_WRITE_SHARE = 0.10;
    private static final double LARGE_FILE_SHARE = 0.10;

    /** Storage tests of one run plus the session that owns their files: close it to delete every file created. */
    public static final class Plan implements AutoCloseable {
        public final StorageSession session;
        public final List<BenchmarkTest> tests;

        Plan(StorageSession session, List<BenchmarkTest> tests) {
            this.session = session;
            this.tests = Collections.unmodifiableList(tests);
        }

        @Override
        public void close() {
            session.close();
        }
    }

    private StorageTestCatalog() {
    }

    public static Plan create(ExecutionProfile profile, EngineEnvironment environment, StorageIo io, boolean useDirectIo, Consumer<String> log) {
        return create(profile, environment, io, StorageTestOptions.withDirectIo(useDirectIo), log);
    }

    public static Plan create(ExecutionProfile profile, EngineEnvironment environment, StorageIo io, StorageTestOptions options, Consumer<String> log) {
        StorageSession session = new StorageSession(profile, environment, io, options, log);
        List<BenchmarkTest> tests = new ArrayList<>();
        tests.add(io(session, "storage.seq.read", "Sequential read (SEQ 1MiB QD8)", "MB/s", ScoreKind.Storage,
                new IoPattern(IoPattern.Direction.Read, IoPattern.Access.Sequential, 1 << 20, 8), 0, true));
        tests.add(io(session, "storage.seq.write", "Sequential write (SEQ 1MiB QD8)", "MB/s", ScoreKind.Storage,
                new IoPattern(IoPattern.Direction.Write, IoPattern.Access.Sequential, 1 << 20, 8), SEQ_WRITE_SHARE, false));
        tests.add(io(session, "storage.rnd4k.read.qd32", "Random 4K read (RND 4KiB QD32)", "IOPS", ScoreKind.Storage,
                new IoPattern(IoPattern.Direction.Read, IoPattern.Access.Random, 4096, 32), 0, false));
        tests.add(io(session, "storage.rnd4k.write.qd32", "Random 4K write (RND 4KiB QD32)", "IOPS", ScoreKind.Storage,
                new IoPattern(IoPattern.Direction.Write, IoPattern.Access.Random, 4096, 32), RANDOM_Q32_WRITE_SHARE, false));
        tests.add(io(session, "storage.rnd4k.read.qd1", "Random 4K read (RND 4KiB QD1)", "IOPS", ScoreKind.Storage,
                new IoPattern(IoPattern.Direction.Read, IoPattern.Access.Random, 4096, 1), 0, false));
        tests.add(io(session, "storage.rnd4k.write.qd1", "Random 4K write (RND 4KiB QD1)", "IOPS", ScoreKind.Storage,
                new IoPattern(IoPattern.Direction.Write, IoPattern.Access.Random, 4096, 1), RANDOM_Q1_WRITE_SHARE, false));
        if (profile.includeDeepAnalysis) {
            tests.add(io(session, "storage.seq.read.qd1", "Sequential read (SEQ 1MiB QD1)", "MB/s", null,
                    new IoPattern(IoPattern.Direction.Read, IoPattern.Access.Sequential, 1 << 20, 1), 0, false));
            tests.add(io(session, "storage.seq.write.qd1", "Sequential write (SEQ 1MiB QD1)", "MB/s", null,
                    new IoPattern(IoPattern.Direction.Write, IoPattern.Access.Sequential, 1 << 20, 1), SEQ_Q1_WRITE_SHARE, false));
        }
        tests.add(new BlockSizeSweepTest(definition("storage.blocksweep.read", "Block size sweep (sequential read, Q4)", "MB/s", null,
                ThreadingMode.MultiThread, "Sequential reads with 4 KiB to 4 MiB blocks at queue depth 4. Primary value: best throughput."),
                session, IoPattern.Direction.Read, 0));
        if (profile.includeDeepAnalysis) {
            tests.add(new BlockSizeSweepTest(definition("storage.blocksweep.write", "Block size sweep (sequential write, Q4)", "MB/s", null,
                    ThreadingMode.MultiThread, "Sequential writes with 4 KiB to 4 MiB blocks at queue depth 4. Primary value: best throughput."),
                    session, IoPattern.Direction.Write, SWEEP_WRITE_SHARE));
        }
        tests.add(new CacheInfluenceTest(definition("storage.cache.read", "OS cache influence (buffered re-read)", "MB/s", null,
                ThreadingMode.SingleThread, "Reads the test file through the OS cache twice: the repeated read shows the cache (RAM) speed, not the device."),
                session));
        tests.add(new SmallFilesTest(definition("storage.files.small", "Small files (4 KiB create / read / delete)", "files/s", null,
                ThreadingMode.SingleThread, "Durable creation of 4 KiB files, uncached read back and deletion. Primary value: files created per second."),
                session, SMALL_FILES_SHARE));
        if (profile.includeDeepAnalysis) {
            tests.add(new LargeFileWriteTest(definition("storage.files.large", "Large file write (buffered + flush)", "MB/s", null,
                    ThreadingMode.SingleThread, "Writes a large new file through the OS cache and flushes it to the device, like a file copy."),
                    session, LARGE_FILE_SHARE));
        }
        return new Plan(session, tests);
    }

    private static IoThroughputTest io(StorageSession session, String id, String name, String unit, ScoreKind scoreKind, IoPattern pattern,
            double writeShare, boolean includesFileCreation) {
        return new IoThroughputTest(definition(id, name, unit, scoreKind, pattern.queueDepth > 1 ? ThreadingMode.MultiThread : ThreadingMode.SingleThread,
                pattern.label() + ": " + pattern.queueDepth + " request(s) in flight, one per thread (synchronous I/O), on the application's test file, bypassing the OS cache where supported."),
                session, pattern, writeShare, includesFileCreation);
    }

    private static TestDefinition definition(String id, String name, String unit, ScoreKind scoreKind, ThreadingMode threading, String description) {
        return new TestDefinition(id, BenchmarkCategory.Storage, name, unit, MetricDirection.HigherIsBetter, WorkloadClass.Portable, threading,
                scoreKind, description);
    }
}
