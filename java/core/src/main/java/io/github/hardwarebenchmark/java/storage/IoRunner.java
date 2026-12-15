package io.github.hardwarebenchmark.java.storage;

import io.github.hardwarebenchmark.java.core.CancellationToken;
import io.github.hardwarebenchmark.java.core.DeterministicRandom;
import io.github.hardwarebenchmark.java.core.WorkerGroup;
import java.io.IOException;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.util.concurrent.atomic.AtomicBoolean;
import java.util.concurrent.atomic.AtomicLong;

/**
 * Executes an {@link IoPattern} against the session data file (the .NET IoRunner): the queue depth is that many
 * worker threads, each with one synchronous I/O in flight. Sequential workers share an advancing cursor; random
 * workers use deterministic offset streams. Nothing is allocated per operation.
 */
public final class IoRunner implements AutoCloseable {
    /** Outcome of one timed I/O run. */
    public static final class Measurement {
        public long bytes;
        public long operations;
        public double seconds;
        public LatencyHistogram latency;
        public long dataErrors;
        public boolean budgetLimited;

        public double megabytesPerSecond() {
            return seconds > 0 ? bytes / seconds / 1e6 : 0;
        }

        public double iops() {
            return seconds > 0 ? operations / seconds : 0;
        }
    }

    private final StorageSession session;
    private final StorageSession.DataFile file;
    private final IoPattern pattern;
    private final WorkerGroup group;
    private final IoBuffer[] buffers;
    private final ByteBuffer[] patternViews;

    public IoRunner(StorageSession session, StorageSession.DataFile file, IoPattern pattern) {
        if (pattern.blockSize % StorageSession.ALIGNMENT != 0 || pattern.blockSize > session.patternBytes || file.length < pattern.blockSize) {
            throw new IllegalArgumentException("Block size must be a multiple of 4 KiB and not larger than the data pattern or the file.");
        }
        this.session = session;
        this.file = file;
        this.pattern = pattern;
        group = new WorkerGroup(pattern.queueDepth);
        buffers = new IoBuffer[pattern.queueDepth];
        patternViews = new ByteBuffer[pattern.queueDepth];
        ByteBuffer source = session.pattern().buffer;
        for (int i = 0; i < buffers.length; i++) {
            buffers[i] = session.io.allocate(pattern.blockSize);
            patternViews[i] = source.duplicate().order(ByteOrder.LITTLE_ENDIAN);
        }
    }

    /**
     * Runs until {@code seconds} elapse or, for writes, {@code byteLimit} bytes are issued. For files opened without
     * cache bypass, writes are flushed to the device inside the timed interval.
     */
    public Measurement run(double seconds, long byteLimit, long seed, CancellationToken token) throws IOException {
        final int workers = pattern.queueDepth;
        final LatencyHistogram[] histograms = new LatencyHistogram[workers];
        final long[] bytes = new long[workers];
        final long[] errors = new long[workers];
        for (int i = 0; i < workers; i++) {
            histograms[i] = new LatencyHistogram();
        }
        final int patternBytes = session.patternBytes;
        final IoHandle handle = file.handle;
        final int block = pattern.blockSize;
        final long blocksInFile = file.length / block;
        final int randomRange = (int) Math.min(Integer.MAX_VALUE, blocksInFile);
        final boolean isWrite = pattern.isWrite();
        final boolean sequential = pattern.access == IoPattern.Access.Sequential;
        final AtomicLong cursor = new AtomicLong();
        final AtomicLong issued = new AtomicLong();
        final AtomicBoolean budgetLimited = new AtomicBoolean();
        final long deadline = System.nanoTime() + (long) (seconds * 1e9);

        long nanos = group.run(w -> {
            ByteBuffer buffer = buffers[w].buffer;
            ByteBuffer source = patternViews[w];
            DeterministicRandom random = new DeterministicRandom(seed + (w * 0x9E3779B97F4A7C15L));
            LatencyHistogram histogram = histograms[w];
            long done = 0;
            long failures = 0;
            while (!token.isCancellationRequested() && System.nanoTime() < deadline) {
                long offset = sequential
                        ? ((cursor.incrementAndGet() - 1) % blocksInFile) * block
                        : random.nextInt(randomRange) * (long) block;
                int patternOffset = (int) (offset % patternBytes);
                if (isWrite && issued.addAndGet(block) > byteLimit) {
                    budgetLimited.set(true);
                    break;
                }
                long start = System.nanoTime();
                if (isWrite) {
                    handle.write(IoBuffer.window(source, patternOffset, block), offset);
                } else if (handle.read(IoBuffer.window(buffer, 0, block), offset) != block
                        || buffer.getLong(0) != source.getLong(patternOffset)) {
                    failures++;
                }
                histogram.record(System.nanoTime() - start);
                done++;
            }
            bytes[w] = done * block;
            errors[w] = failures;
            return done;
        });

        if (isWrite && !file.handle.bypassesCache()) {
            long flushStart = System.nanoTime();
            handle.sync();
            nanos += System.nanoTime() - flushStart;
        }
        token.throwIfCancellationRequested();
        Measurement m = new Measurement();
        m.latency = new LatencyHistogram();
        for (int w = 0; w < workers; w++) {
            m.latency.add(histograms[w]);
            m.bytes += bytes[w];
            m.dataErrors += errors[w];
            m.operations += group.results()[w];
        }
        m.seconds = nanos / 1e9;
        m.budgetLimited = budgetLimited.get();
        return m;
    }

    @Override
    public void close() {
        group.close();
        for (IoBuffer buffer : buffers) {
            if (buffer != null) {
                buffer.close();
            }
        }
    }
}
