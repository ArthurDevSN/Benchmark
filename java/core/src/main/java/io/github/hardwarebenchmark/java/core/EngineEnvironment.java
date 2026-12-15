package io.github.hardwarebenchmark.java.core;

import java.io.File;

/** What the tests need to know about the device. */
public final class EngineEnvironment {
    public final boolean mobile;
    public final int logicalProcessors;
    public final long totalMemoryBytes;
    /** Null when unknown. */
    public final Long availableMemoryBytes;
    public final CacheSizes caches;
    /** Maximum Java heap (Runtime.maxMemory): the memory tests allocate their buffers there. */
    public final long heapLimitBytes;
    /** Directory for the storage test files (app-specific, no permission needed). */
    public final File storageDirectory;
    public final long pageSizeBytes;

    public EngineEnvironment(boolean mobile, int logicalProcessors, long totalMemoryBytes, Long availableMemoryBytes,
            CacheSizes caches, long heapLimitBytes, File storageDirectory, long pageSizeBytes) {
        this.mobile = mobile;
        this.logicalProcessors = logicalProcessors;
        this.totalMemoryBytes = totalMemoryBytes;
        this.availableMemoryBytes = availableMemoryBytes;
        this.caches = caches;
        this.heapLimitBytes = heapLimitBytes;
        this.storageDirectory = storageDirectory;
        this.pageSizeBytes = pageSizeBytes;
    }

    /** Free room in the Java heap now: the limit minus what is in use. */
    public static long heapHeadroomBytes() {
        Runtime runtime = Runtime.getRuntime();
        return runtime.maxMemory() - (runtime.totalMemory() - runtime.freeMemory());
    }
}
