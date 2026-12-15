package io.github.hardwarebenchmark.java.ios;

import io.github.hardwarebenchmark.java.core.RuntimeHooks;
import io.github.hardwarebenchmark.java.core.SharedResources;
import io.github.hardwarebenchmark.java.gpu.GpuApi;
import io.github.hardwarebenchmark.java.gpu.GpuContext;
import io.github.hardwarebenchmark.java.gpu.GpuUnavailableException;
import io.github.hardwarebenchmark.java.report.ReportSerializer;
import io.github.hardwarebenchmark.java.report.ReportStore;
import io.github.hardwarebenchmark.java.run.BenchmarkPlatform;
import io.github.hardwarebenchmark.java.run.BenchmarkRun;
import io.github.hardwarebenchmark.java.run.RunSession;
import io.github.hardwarebenchmark.java.scoring.ScoringModel;
import io.github.hardwarebenchmark.java.scoring.ScoringReferenceSet;

import org.robovm.apple.dispatch.DispatchQueue;
import org.robovm.apple.foundation.Foundation;
import org.robovm.apple.foundation.NSArray;
import org.robovm.apple.foundation.NSBundle;
import org.robovm.apple.foundation.NSFileManager;
import org.robovm.apple.foundation.NSPathUtilities;
import org.robovm.apple.foundation.NSSearchPathDirectory;
import org.robovm.apple.foundation.NSSearchPathDomainMask;
import org.robovm.apple.foundation.NSString;
import org.robovm.apple.foundation.NSURL;
import org.robovm.rt.GC;

import java.io.File;
import java.io.IOException;
import java.io.InputStream;
import java.io.PrintWriter;
import java.io.StringWriter;
import java.util.Collections;
import java.util.List;
import java.util.Locale;

/**
 * Process-wide services, created once at launch on the main thread: the GPU placeholder, GC counter, privacy rules,
 * device names, battery monitor, scoring model, platform, settings and the run session.
 */
public final class IosServices {
    /** The .NET iOS app's message, word for word: its GPU page explains the same thing. */
    public static final String METAL_MESSAGE =
            "The GPU tests need a Metal backend on iOS, which is not implemented yet (OpenGL ES is deprecated there).";

    private static boolean initialized;
    private static IosPlatform platform;
    private static ScoringModel scoring;
    private static RunSession session;
    private static IosSettings settings;
    private static File dataDirectory;
    private static File reportsDirectory;

    private IosServices() {
    }

    /** Installs what the engine needs from iOS; on the main thread (UIKit is read here). Safe to call more than once. */
    public static synchronized void initialize() {
        if (initialized) {
            return;
        }
        String home = NSPathUtilities.getHomeDirectory();
        // Library/Application Support/HardwareBenchmark, as the .NET iOS app; reports in Documents, which the Files
        // app shows (On My iPhone > HB Java), so that they can be copied or shared from there too.
        dataDirectory = new File(appDirectory(NSSearchPathDirectory.ApplicationSupportDirectory, new File(home, "Library/Application Support")),
                "HardwareBenchmark");
        reportsDirectory = new File(appDirectory(NSSearchPathDirectory.DocumentDirectory, new File(home, "Documents")), "Reports");

        // No Metal backend yet: the GPU tests report why they cannot run, as in the .NET iOS app.
        GpuContext.install(new GpuContext.Factory() {
            @Override
            public List<GpuApi> automaticOrder() {
                return Collections.singletonList(GpuApi.OpenGLES);
            }

            @Override
            public GpuContext create(GpuApi api, List<String> diagnostics) throws GpuUnavailableException {
                throw new GpuUnavailableException(METAL_MESSAGE);
            }
        });
        RuntimeHooks.gcCount = GC::getCount;
        // As the .NET app: the app's home directory (its container) is written as "~" in reports.
        ReportSerializer.setUserPaths(home, System.getProperty("user.name"), false);

        Long pageSize = Darwin.sysctlLong("hw.pagesize");
        IosHardware hardware = new IosHardware(new BatteryMonitor(), IosHardware.DeviceNames.read(), IosRuntime.detect(), dataDirectory);
        platform = new IosPlatform(hardware, pageSize != null ? pageSize : 16384);
        settings = new IosSettings(new File(dataDirectory, "settings.properties"));
        initialized = true;
        log("HardwareBenchmark Java " + platform.runtime().appVersion + " starting: " + platform.runtime().frameworkDescription + ", "
                + platform.runtime().runtimeIdentifier);
    }

    private static File appDirectory(NSSearchPathDirectory kind, File fallback) {
        try {
            NSArray<NSURL> urls = NSFileManager.getDefaultManager().getURLsForDirectory(kind, NSSearchPathDomainMask.UserDomainMask);
            if (urls != null && !urls.isEmpty() && urls.get(0).getPath() != null) {
                return new File(urls.get(0).getPath());
            }
        } catch (RuntimeException e) {
            // Falls back to the standard place in the app's container.
        }
        return fallback;
    }

    public static synchronized IosPlatform platform() {
        requireInitialized();
        return platform;
    }

    public static synchronized IosSettings settings() {
        requireInitialized();
        return settings;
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

    /**
     * The language of the screens: the app's language as iOS chose it (Settings > HB Java > Language, or the
     * system's), among the localizations Info.plist declares (English, Brazilian Portuguese).
     */
    public static Locale locale() {
        List<String> preferred = null;
        try {
            preferred = NSBundle.getMainBundle().getPreferredLocalizations();
        } catch (RuntimeException e) {
            // The JVM's default locale.
        }
        return IosNames.locale(preferred, Locale.getDefault());
    }

    public static ReportStore reports() {
        requireInitialized();
        return new ReportStore(reportsDirectory);
    }

    /** "HardwareBenchmark Java 0.1.0": the generator of exported reports. */
    public static String generator() {
        return "HardwareBenchmark Java " + platform().runtime().appVersion;
    }

    /**
     * The run in progress and the last result, kept for the app's lifetime. Every state change is published on the
     * main queue, where the session must be used.
     */
    public static synchronized RunSession session() {
        requireInitialized();
        if (session == null) {
            DispatchQueue main = DispatchQueue.getMainQueue();
            session = new RunSession(new RunSession.Host() {
                @Override
                public BenchmarkPlatform platform() {
                    return IosServices.platform();
                }

                @Override
                public ScoringModel scoring() throws IOException {
                    return IosServices.scoring();
                }

                @Override
                public File save(BenchmarkRun run) throws IOException {
                    return reports().save(run, generator());
                }

                @Override
                public void log(String message) {
                    IosServices.log(message);
                }

                @Override
                public void logError(String message, Throwable error) {
                    StringWriter trace = new StringWriter();
                    error.printStackTrace(new PrintWriter(trace));
                    IosServices.log(message + " " + trace);
                }
            }, main::async);
        }
        return session;
    }

    /** NSLog: the device log (Console.app, Xcode). The text is an argument, never a format. */
    static void log(String message) {
        Foundation.log("%@", new NSString(message));
    }

    private static void requireInitialized() {
        if (!initialized) {
            throw new IllegalStateException("IosServices.initialize must be called first.");
        }
    }
}
