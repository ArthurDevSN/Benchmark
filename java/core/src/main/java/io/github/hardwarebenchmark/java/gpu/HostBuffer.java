package io.github.hardwarebenchmark.java.gpu;

import java.nio.Buffer;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;

/**
 * Host memory for frame read-backs and transfers, outside the Java heap (an 8K frame is 132 MB): a direct buffer, or
 * what the platform installs instead (Android 8.1+: an anonymous shared-memory mapping, released as soon as it is
 * closed).
 */
public final class HostBuffer implements AutoCloseable {
    /** Platform memory for host buffers. */
    public interface Allocator {
        /** A buffer of exactly {@code bytes} bytes, or null to fall back to a direct buffer. */
        HostBuffer allocate(int bytes);
    }

    private static volatile Allocator allocator;

    final ByteBuffer buffer;
    private Runnable release;

    private HostBuffer(ByteBuffer buffer, Runnable release) {
        this.buffer = buffer.order(ByteOrder.LITTLE_ENDIAN);
        this.release = release;
    }

    /** Installs the platform's allocator (once, at start-up). */
    public static void install(Allocator value) {
        allocator = value;
    }

    /** A host buffer over platform memory; {@code release} frees it when the buffer is closed. */
    public static HostBuffer wrap(ByteBuffer buffer, Runnable release) {
        return new HostBuffer(buffer, release);
    }

    static HostBuffer allocate(long bytes) {
        if (bytes <= 0 || bytes > Integer.MAX_VALUE) {
            throw new GpuWorkloadException("A host buffer of " + bytes + " bytes cannot be allocated.");
        }
        Allocator current = allocator;
        if (current != null) {
            HostBuffer mapped = current.allocate((int) bytes);
            if (mapped != null) {
                return mapped;
            }
        }
        return new HostBuffer(ByteBuffer.allocateDirect((int) bytes), null);
    }

    /** The whole buffer, position 0 (through {@link Buffer}: ByteBuffer's covariant overrides need Android 13). */
    ByteBuffer rewound() {
        Buffer plain = buffer;
        plain.clear();
        return buffer;
    }

    int capacity() {
        return buffer.capacity();
    }

    @Override
    public void close() {
        if (release != null) {
            release.run();
            release = null;
        }
    }
}
