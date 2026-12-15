package io.github.hardwarebenchmark.java.desktop.storage;

import io.github.hardwarebenchmark.java.storage.IoBuffer;
import java.nio.ByteBuffer;
import org.lwjgl.system.MemoryUtil;

/**
 * Page-aligned native buffers (direct I/O needs aligned addresses), freed when the buffer is closed. LWJGL's
 * allocator is used when its native library loads; otherwise a JDK direct buffer is aligned by slicing, and its memory
 * returns with the garbage collector.
 */
public final class AlignedMemory {
    private AlignedMemory() {
    }

    public static IoBuffer allocate(int bytes, int alignment) {
        int rounded = roundUp(bytes, alignment);
        try {
            ByteBuffer block = MemoryUtil.memAlignedAlloc(alignment, rounded);
            if (block != null) {
                ByteBuffer view = slice(block, bytes);
                return new IoBuffer(view, true, () -> MemoryUtil.memAlignedFree(block));
            }
        } catch (RuntimeException | LinkageError | OutOfMemoryError e) {
            // Fall back to the JDK below.
        }
        ByteBuffer raw = ByteBuffer.allocateDirect(rounded + alignment);
        return new IoBuffer(slice(raw.alignedSlice(alignment), bytes), true, () -> { });
    }

    private static ByteBuffer slice(ByteBuffer buffer, int bytes) {
        ByteBuffer view = buffer.duplicate();
        view.position(0);
        view.limit(bytes);
        return view.slice();
    }

    static int roundUp(int value, int unit) {
        long rounded = ((long) value + unit - 1) / unit * unit;
        if (rounded > Integer.MAX_VALUE - unit) {
            throw new IllegalArgumentException("Buffer too large: " + value + " bytes.");
        }
        return (int) rounded;
    }
}
