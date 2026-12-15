package io.github.hardwarebenchmark.java.desktop.platform;

import java.io.File;
import java.util.Map;

/** Where the desktop app keeps its files: the same folders as the .NET app, so both measure the same drive. */
public final class DesktopPaths {
    /** Overrides the Java app's data folder (portable installs, automation, tests). */
    public static final String DATA_DIRECTORY_VARIABLE = "HARDWAREBENCHMARK_JAVA_DATA_DIR";

    private DesktopPaths() {
    }

    /**
     * .NET's LocalApplicationData: %LOCALAPPDATA% on Windows, ~/Library/Application Support on macOS, $XDG_DATA_HOME or
     * ~/.local/share elsewhere.
     */
    public static File localApplicationData(HostOs os, Map<String, String> environment, String home) {
        switch (os) {
            case WINDOWS: {
                String local = environment.get("LOCALAPPDATA");
                return local != null && !local.trim().isEmpty() ? new File(local) : new File(home, "AppData\\Local");
            }
            case MACOS:
                return new File(new File(home, "Library"), "Application Support");
            default: {
                String xdg = environment.get("XDG_DATA_HOME");
                return xdg != null && new File(xdg).isAbsolute() ? new File(xdg) : new File(new File(home, ".local"), "share");
            }
        }
    }

    /** The .NET app's data folder, LocalApplicationData/HardwareBenchmark: the storage tests write in its StorageTest folder. */
    public static File benchmarkRoot(HostOs os) {
        return new File(localApplicationData(os, System.getenv(), System.getProperty("user.home", ".")), "HardwareBenchmark");
    }

    /** The Java app's own files (reports, settings): the override variable, or HardwareBenchmark/Java. */
    public static File javaData(HostOs os) {
        String overridden = System.getenv(DATA_DIRECTORY_VARIABLE);
        if (overridden != null && !overridden.trim().isEmpty()) {
            return new File(overridden).getAbsoluteFile();
        }
        return new File(benchmarkRoot(os), "Java");
    }
}
