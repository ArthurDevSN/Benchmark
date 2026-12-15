package io.github.hardwarebenchmark.java.gpu;

import android.annotation.SuppressLint;
import android.annotation.TargetApi;
import android.os.Build;
import android.os.SharedMemory;
import android.system.ErrnoException;

import java.nio.ByteBuffer;

/** Host buffers in anonymous shared memory (Android 8.1+): outside the Java heap and unmapped as soon as they are closed. */
public final class SharedMemoryHostBuffers implements HostBuffer.Allocator {
    @Override
    public HostBuffer allocate(int bytes) {
        return Build.VERSION.SDK_INT >= Build.VERSION_CODES.O_MR1 ? Api27.allocate(bytes) : null;
    }

    @TargetApi(Build.VERSION_CODES.O_MR1)
    @SuppressLint("UseRequiresApi") // @RequiresApi is AndroidX (not used); the only caller checks SDK_INT >= 27
    private static final class Api27 {
        static HostBuffer allocate(int bytes) {
            try {
                final SharedMemory memory = SharedMemory.create("hb-gpu", bytes);
                final ByteBuffer mapped = memory.mapReadWrite();
                return HostBuffer.wrap(mapped, () -> {
                    SharedMemory.unmap(mapped);
                    memory.close();
                });
            } catch (ErrnoException | RuntimeException e) {
                return null;
            }
        }
    }
}
