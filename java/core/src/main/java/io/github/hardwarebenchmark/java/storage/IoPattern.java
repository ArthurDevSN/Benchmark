package io.github.hardwarebenchmark.java.storage;

import io.github.hardwarebenchmark.java.core.Fmt;

/** An I/O workload: direction, access pattern, block size and queue depth. */
public final class IoPattern {
    public enum Access { Sequential, Random }

    public enum Direction { Read, Write }

    public final Direction direction;
    public final Access access;
    public final int blockSize;
    public final int queueDepth;

    public IoPattern(Direction direction, Access access, int blockSize, int queueDepth) {
        this.direction = direction;
        this.access = access;
        this.blockSize = blockSize;
        this.queueDepth = queueDepth;
    }

    public boolean isWrite() {
        return direction == Direction.Write;
    }

    /** "SEQ 1MiB QD8", "RND 4KiB QD32": the queue depth is that many threads doing synchronous I/O. */
    public String label() {
        return (access == Access.Sequential ? "SEQ" : "RND") + " " + Fmt.sizeLabel(blockSize) + " QD" + queueDepth;
    }
}
