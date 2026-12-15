package io.github.hardwarebenchmark.java.desktop;

import io.github.hardwarebenchmark.java.core.RuntimeHooks;
import io.github.hardwarebenchmark.java.core.SharedResources;
import io.github.hardwarebenchmark.java.desktop.gpu.DesktopGpu;
import io.github.hardwarebenchmark.java.desktop.platform.DesktopPaths;
import io.github.hardwarebenchmark.java.desktop.platform.DesktopPlatform;
import io.github.hardwarebenchmark.java.desktop.platform.DesktopRuntime;
import io.github.hardwarebenchmark.java.desktop.platform.HostOs;
import io.github.hardwarebenchmark.java.gpu.HostBuffer;
import io.github.hardwarebenchmark.java.report.ReportSerializer;
import io.github.hardwarebenchmark.java.report.ReportStore;
import io.github.hardwarebenchmark.java.scoring.ScoringModel;
import io.github.hardwarebenchmark.java.scoring.ScoringReferenceSet;

import org.lwjgl.system.MemoryUtil;

import java.io.File;
import java.io.IOException;
import java.io.InputStream;
import java.nio.ByteBuffer;

/** Process-wide services, created once: OpenGL, host memory, GC counter, privacy rules, scoring model and platform. */
public final class DesktopServices {
    private static boolean initialized;
    private static DesktopPlatform platform;
    private static ScoringModel scoring;
    private static File dataDirectory;

    private DesktopServices() {
    }

    /** Installs what the engine needs from the desktop. Safe to call more than once. */
    public static synchronized void initialize() {
        if (initialized) {
            return;
        }
        DesktopGpu.install();
        // Frame read-backs outside the Java heap, freed as soon as a test closes them (direct buffers wait for a GC).
        HostBuffer.install(bytes -> {
            try {
                ByteBuffer memory = MemoryUtil.memAlloc(bytes);
                return HostBuffer.wrap(memory, () -> MemoryUtil.memFree(memory));
            } catch (OutOfMemoryError | RuntimeException ex) {
                return null;
            }
        });
        RuntimeHooks.gcCount = DesktopRuntime::gcCount;
        // As the .NET app: the home directory and the user name in media paths never appear in a report.
        HostOs os = HostOs.current();
        ReportSerializer.setUserPaths(System.getProperty("user.home"), System.getProperty("user.name"), os == HostOs.WINDOWS || os == HostOs.MACOS);
        initialized = true;
    }

    /** HBS-1, with the reference values the .NET app scores against (a shared file, copied by the build). */
    public static synchronized ScoringModel scoring() throws IOException {
        if (scoring == null) {
            try (InputStream stream = SharedResources.open("scoring/hbs-1.references.json")) {
                scoring = new ScoringModel(ScoringReferenceSet.load(stream));
            }
        }
        return scoring;
    }

    public static synchronized DesktopPlatform platform() {
        if (platform == null) {
            platform = new DesktopPlatform(HostOs.current());
        }
        return platform;
    }

    /** The Java app's data folder (reports, settings); --data-dir replaces it before the first use. */
    public static synchronized File dataDirectory() {
        if (dataDirectory == null) {
            dataDirectory = DesktopPaths.javaData(HostOs.current());
        }
        return dataDirectory;
    }

    public static synchronized void setDataDirectory(File directory) {
        dataDirectory = directory.getAbsoluteFile();
    }

    public static ReportStore reports() {
        return new ReportStore(new File(dataDirectory(), "reports"));
    }

    /** "HardwareBenchmark Java 0.1.0": the generator of exported reports. */
    public static String generator() {
        return "HardwareBenchmark Java " + platform().runtime().appVersion;
    }
}
