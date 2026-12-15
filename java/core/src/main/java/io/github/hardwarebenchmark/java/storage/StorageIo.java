package io.github.hardwarebenchmark.java.storage;

import java.io.File;
import java.io.IOException;

/** The file operations the storage tests need, implemented by each platform (android.system.Os, FileChannel, ...). */
public interface StorageIo {
    /** Creates a new file (fails if the path exists, so links are never followed), bypassing the cache when asked and possible. */
    IoHandle createNew(File path, boolean bypass) throws IOException;

    /** Creates a new file whose writes are synchronous (O_SYNC, .NET's FileOptions.WriteThrough). */
    IoHandle createNewSynchronous(File path) throws IOException;

    /** Opens a file the application created earlier. */
    IoHandle open(File path, boolean write, boolean bypass) throws IOException;

    /** Flushes the file and asks the kernel to drop its cached pages; false when the platform offers no way to drop them. */
    boolean dropCache(IoHandle handle);

    /** A direct buffer for I/O, page-aligned when {@link #supportsBypass()} is true. */
    IoBuffer allocate(int bytes);

    /** Whether cache bypass can be used (O_DIRECT known for this CPU and aligned buffers available). */
    boolean supportsBypass();

    /**
     * The type of the file system holding {@code path} ("NTFS", "apfs"...) where /proc/self/mounts does not exist;
     * null when unknown.
     */
    default String fileSystemType(File path) {
        return null;
    }

    /** Why cache bypass is not available, shown when the run asked for it and {@link #supportsBypass()} is false. */
    default String bypassUnavailableReason() {
        return "Cache bypass is not available on this platform: the OS cache is in use.";
    }
}
