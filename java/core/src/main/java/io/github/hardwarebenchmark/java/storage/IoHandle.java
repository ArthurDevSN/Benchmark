package io.github.hardwarebenchmark.java.storage;

import java.io.Closeable;
import java.io.IOException;
import java.nio.ByteBuffer;

/** An open file with positional I/O (pread / pwrite), safe to use from several threads at once. */
public abstract class IoHandle implements Closeable {
    public final CacheBypassMode mode;

    protected IoHandle(CacheBypassMode mode) {
        this.mode = mode;
    }

    public boolean bypassesCache() {
        return mode != CacheBypassMode.None;
    }

    /** One pread of the buffer's remaining bytes at {@code offset}; returns the bytes read (short at end of file). */
    public abstract int read(ByteBuffer buffer, long offset) throws IOException;

    /** Writes all the buffer's remaining bytes at {@code offset}. */
    public abstract void write(ByteBuffer buffer, long offset) throws IOException;

    /** Flushes the file's data to the device (fsync). */
    public abstract void sync() throws IOException;
}
