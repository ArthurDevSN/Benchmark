package io.github.hardwarebenchmark.java.gpu;

import android.annotation.SuppressLint;
import android.annotation.TargetApi;
import android.os.Build;
import android.os.SharedMemory;
import android.system.ErrnoException;

import java.nio.Buffer;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;

/**
 * Host memory for frame read-backs and transfers. On Android 8.1+ it is an anonymous shared-memory mapping, outside
 * the Java heap (an 8K frame is 132 MB) and released as soon as it is closed; otherwise a direct buffer.
 */
final class HostBuffer implements AutoCloseable {
    final ByteBuffer buffer;
    private Runnable release;

    private HostBuffer(ByteBuffer buffer, Runnable release) {
        this.buffer = buffer.order(ByteOrder.LITTLE_ENDIAN);
        this.release = release;
    }

    static HostBuffer allocate(long bytes) {
        if (bytes <= 0 || bytes > Integer.MAX_VALUE) {
            throw new GpuWorkloadException("A host buffer of " + bytes + " bytes cannot be allocated.");
        }
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O_MR1) {
            HostBuffer mapped = Api27.allocate((int) bytes);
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

    @TargetApi(Build.VERSION_CODES.O_MR1)
    @SuppressLint("UseRequiresApi") // @RequiresApi is AndroidX (not used); the only caller checks SDK_INT >= 27
    private static final class Api27 {
        static HostBuffer allocate(int bytes) {
            try {
                final SharedMemory memory = SharedMemory.create("hb-gpu", bytes);
                final ByteBuffer mapped = memory.mapReadWrite();
                return new HostBuffer(mapped, () -> {
                    SharedMemory.unmap(mapped);
                    memory.close();
                });
            } catch (ErrnoException | RuntimeException e) {
                return null;
            }
        }
    }
}
