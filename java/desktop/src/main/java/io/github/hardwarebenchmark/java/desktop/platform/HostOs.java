package io.github.hardwarebenchmark.java.desktop.platform;

import java.util.Locale;

/** The desktop operating system the app runs on. */
public enum HostOs {
    WINDOWS,
    MACOS,
    LINUX,
    /** FreeBSD and other Unix systems: treated like Linux where the same files or commands exist. */
    OTHER_UNIX;

    private static final HostOs CURRENT = detect(System.getProperty("os.name", ""));

    public static HostOs current() {
        return CURRENT;
    }

    static HostOs detect(String osName) {
        String name = osName.toLowerCase(Locale.ROOT);
        if (name.startsWith("windows")) {
            return WINDOWS;
        }
        if (name.startsWith("mac") || name.startsWith("darwin")) {
            return MACOS;
        }
        if (name.startsWith("linux")) {
            return LINUX;
        }
        return OTHER_UNIX;
    }

    public boolean isUnix() {
        return this != WINDOWS;
    }
}
