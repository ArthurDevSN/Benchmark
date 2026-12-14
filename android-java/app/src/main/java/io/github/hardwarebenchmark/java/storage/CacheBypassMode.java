package io.github.hardwarebenchmark.java.storage;

/** How file data bypasses the operating system page cache. */
public enum CacheBypassMode {
    /** No bypass: reads and writes go through the OS cache (results may reflect RAM speed). */
    None,
    /** Linux / Android {@code O_DIRECT}. */
    LinuxODirect;

    public String describe() {
        return this == LinuxODirect ? "O_DIRECT" : "none (OS cache in use)";
    }
}
