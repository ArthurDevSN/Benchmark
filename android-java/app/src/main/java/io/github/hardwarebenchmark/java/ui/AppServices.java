package io.github.hardwarebenchmark.java.ui;

import android.content.Context;
import android.os.Debug;

import io.github.hardwarebenchmark.java.core.RuntimeHooks;
import io.github.hardwarebenchmark.java.gpu.ShaderSources;
import io.github.hardwarebenchmark.java.report.ReportSerializer;
import io.github.hardwarebenchmark.java.scoring.ScoringModel;
import io.github.hardwarebenchmark.java.scoring.ScoringReferenceSet;

import java.io.IOException;
import java.io.InputStream;
import java.util.Locale;

/** Process-wide services, created once: shader sources, GC counter, scoring model, platform and texts. */
public final class AppServices {
    private static boolean initialized;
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
        ShaderSources.installAssets(app.getAssets());
        RuntimeHooks.gcCount = AppServices::gcCount;
        // The private app directory is written as "~" in reports, as the .NET app writes its home directory.
        ReportSerializer.setUserDirectory(app.getFilesDir().getAbsolutePath());
        initialized = true;
    }

    /** HBS-1, with the reference values the .NET app scores against (assets/scoring, copied by the build). */
    public static synchronized ScoringModel scoring(Context context) throws IOException {
        if (scoring == null) {
            try (InputStream stream = context.getApplicationContext().getAssets().open("scoring/hbs-1.references.json")) {
                scoring = new ScoringModel(ScoringReferenceSet.load(stream));
            }
        }
        return scoring;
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
            texts = Texts.load(context.getApplicationContext().getAssets(), locale);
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
