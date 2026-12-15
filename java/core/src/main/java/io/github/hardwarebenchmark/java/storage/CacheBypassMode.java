package io.github.hardwarebenchmark.java.storage;

/** How file data bypasses the operating system page cache (the .NET CacheBypassMode). */
public enum CacheBypassMode {
    /** No bypass: reads and writes go through the OS cache (results may reflect RAM speed). */
    None,
    /** Linux / Android {@code O_DIRECT}. */
    LinuxODirect,
    /** Windows {@code FILE_FLAG_NO_BUFFERING}. */
    WindowsNoBuffering,
    /** macOS / iOS {@code fcntl(F_NOCACHE)}. */
    AppleNoCache;

    public String describe() {
        switch (this) {
            case LinuxODirect:
                return "O_DIRECT";
            case WindowsNoBuffering:
                return "FILE_FLAG_NO_BUFFERING";
            case AppleNoCache:
                return "F_NOCACHE";
            default:
                return "none (OS cache in use)";
        }
    }
}
