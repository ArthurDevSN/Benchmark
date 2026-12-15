package io.github.hardwarebenchmark.java.storage;

/** Where and how the storage tests run, as the .NET StorageTestOptions. */
public final class StorageTestOptions {
    /**
     * Folder whose volume the storage tests measure (their files go to a "HardwareBenchmark-StorageTest" folder inside
     * it); null = the application's data folder.
     */
    public final String targetDirectory;
    /** Size of the test file; null = the size of the mode (it is always reduced to fit the free space). */
    public final Long fileSizeBytes;
    /** Bypass the OS page cache where the platform allows it. */
    public final boolean useDirectIo;

    public StorageTestOptions(String targetDirectory, Long fileSizeBytes, boolean useDirectIo) {
        this.targetDirectory = targetDirectory == null || targetDirectory.trim().isEmpty() ? null : targetDirectory;
        this.fileSizeBytes = fileSizeBytes;
        this.useDirectIo = useDirectIo;
    }

    /** The application's data folder, the size of the mode, cache bypassed. */
    public static StorageTestOptions defaults() {
        return new StorageTestOptions(null, null, true);
    }

    public static StorageTestOptions withDirectIo(boolean useDirectIo) {
        return new StorageTestOptions(null, null, useDirectIo);
    }
}
