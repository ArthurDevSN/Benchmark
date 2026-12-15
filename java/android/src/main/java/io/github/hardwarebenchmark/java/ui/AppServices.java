package io.github.hardwarebenchmark.java.ui;

import android.content.Context;
import android.os.Debug;
import android.os.Handler;
import android.os.Looper;
import android.util.Log;

import io.github.hardwarebenchmark.java.core.RuntimeHooks;
import io.github.hardwarebenchmark.java.core.SharedResources;
import io.github.hardwarebenchmark.java.export.ReportFiles;
import io.github.hardwarebenchmark.java.gpu.AndroidGlBackend;
import io.github.hardwarebenchmark.java.gpu.EglContext;
import io.github.hardwarebenchmark.java.gpu.Gl;
import io.github.hardwarebenchmark.java.gpu.GpuContext;
import io.github.hardwarebenchmark.java.gpu.HostBuffer;
import io.github.hardwarebenchmark.java.gpu.SharedMemoryHostBuffers;
import io.github.hardwarebenchmark.java.report.ReportSerializer;
import io.github.hardwarebenchmark.java.run.BenchmarkPlatform;
import io.github.hardwarebenchmark.java.run.BenchmarkRun;
import io.github.hardwarebenchmark.java.run.RunSession;
import io.github.hardwarebenchmark.java.scoring.ScoringModel;
import io.github.hardwarebenchmark.java.scoring.ScoringReferenceSet;

import java.io.File;
import java.io.IOException;
import java.io.InputStream;
import java.util.Locale;

/** Process-wide services, created once: OpenGL ES, GC counter, scoring model, platform, run session and texts. */
public final class AppServices {
    private static final String TAG = "HardwareBenchmark";
    private static Context application;
    private static boolean initialized;
    private static RunSession session;
    private static ScoringModel scoring;
    private static AndroidPlatform platform;
    private static Texts texts;
    private static Locale textsLocale;

    private AppServices() {
    }

    /** Installs what the engine needs from Android. Safe to call more than once. */
    public static synchronized void initialize(Context context) {
        if (initialized) {
            return;
        }
        Context app = context.getApplicationContext();
        application = app;
        Gl.install(new AndroidGlBackend());
        GpuContext.install(EglContext.FACTORY);
        HostBuffer.install(new SharedMemoryHostBuffers());
        RuntimeHooks.gcCount = AppServices::gcCount;
        // The private app directory is written as "~" in reports, as the .NET app writes its home directory.
        ReportSerializer.setUserDirectory(app.getFilesDir().getAbsolutePath());
        initialized = true;
    }

    /** HBS-1, with the reference values the .NET app scores against (a shared file, copied by the build). */
    public static synchronized ScoringModel scoring(Context context) throws IOException {
        if (scoring == null) {
            try (InputStream stream = SharedResources.open("scoring/hbs-1.references.json")) {
                scoring = new ScoringModel(ScoringReferenceSet.load(stream));
            }
        }
        return scoring;
    }

    /**
     * The run in progress and the last result, kept for the whole process so that a recreated activity finds them.
     * Every state change is published on the main thread, where the session must be used.
     */
    public static synchronized RunSession session() {
        if (session == null) {
            Context app = application;
            if (app == null) {
                throw new IllegalStateException("AppServices.initialize must be called first.");
            }
            Handler main = new Handler(Looper.getMainLooper());
            session = new RunSession(new RunSession.Host() {
                @Override
                public BenchmarkPlatform platform() {
                    return AppServices.platform(app);
                }

                @Override
                public ScoringModel scoring() throws IOException {
                    return AppServices.scoring(app);
                }

                @Override
                public File save(BenchmarkRun run) throws IOException {
                    return ReportFiles.save(app, run, generator(app));
                }

                @Override
                public void log(String message) {
                    Log.i(TAG, message);
                }

                @Override
                public void logError(String message, Throwable error) {
                    Log.e(TAG, message, error);
                }
            }, main::post);
        }
        return session;
    }

    public static synchronized AndroidPlatform platform(Context context) {
        if (platform == null) {
            platform = new AndroidPlatform(context.getApplicationContext());
        }
        return platform;
    }

    /** Texts of the given locale (reloaded when the user changes the language). */
    public static synchronized Texts texts(Context context, Locale locale) throws IOException {
        if (texts == null || !locale.equals(textsLocale)) {
            texts = Texts.load(locale);
            textsLocale = locale;
        }
        return texts;
    }

    /** "HardwareBenchmark Java 0.1.0": the generator of exported reports. */
    public static String generator(Context context) {
        return "HardwareBenchmark Java " + platform(context).runtime().appVersion;
    }

    private static long gcCount() {
        String value = Debug.getRuntimeStat("art.gc.gc-count");
        if (value == null) {
            return -1;
        }
        try {
            return Long.parseLong(value.trim());
        } catch (NumberFormatException ex) {
            return -1;
        }
    }
}
