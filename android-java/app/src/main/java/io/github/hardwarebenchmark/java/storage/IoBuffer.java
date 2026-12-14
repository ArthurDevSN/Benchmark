package io.github.hardwarebenchmark.java.storage;

import java.nio.Buffer;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;

/** A direct buffer for file I/O; page-aligned when the platform allows it (required by O_DIRECT). */
public final class IoBuffer implements AutoCloseable {
    public final ByteBuffer buffer;
    public final boolean aligned;
    private Runnable release;

    public IoBuffer(ByteBuffer buffer, boolean aligned, Runnable release) {
        this.buffer = buffer.order(ByteOrder.LITTLE_ENDIAN);
        this.aligned = aligned;
        this.release = release;
    }

    public int capacity() {
        return buffer.capacity();
    }

    /**
     * Sets the window used by the next read or write. The calls go through {@link Buffer}: ByteBuffer's covariant
     * overrides do not exist before Android 13.
     */
    public static ByteBuffer window(ByteBuffer buffer, int position, int length) {
        Buffer plain = buffer;
        plain.clear();
        plain.position(position);
        plain.limit(position + length);
        return buffer;
    }

    @Override
    public synchronized void close() {
        if (release != null) {
            release.run();
            release = null;
        }
    }
}
