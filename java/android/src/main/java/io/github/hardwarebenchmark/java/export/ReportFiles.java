package io.github.hardwarebenchmark.java.export;

import android.content.Context;

import io.github.hardwarebenchmark.java.report.ReportStore;
import io.github.hardwarebenchmark.java.run.BenchmarkRun;

import java.io.File;
import java.io.IOException;
import java.io.OutputStream;
import java.util.List;

/**
 * Saved reports: every finished run is written as an hb-report file (the .NET app's report format, importable
 * there) in the app's results folder, Android/data/io.github.hardwarebenchmark.java/files/results.
 */
public final class ReportFiles {
    private ReportFiles() {
    }

    public static File directory(Context context) {
        File external = context.getExternalFilesDir("results");
        File directory = external != null ? external : new File(context.getFilesDir(), "results");
        if (!directory.isDirectory() && !directory.mkdirs() && !directory.isDirectory()) {
            directory = new File(context.getFilesDir(), "results");
            //noinspection ResultOfMethodCallIgnored
            directory.mkdirs();
        }
        return directory;
    }

    public static ReportStore store(Context context) {
        return new ReportStore(directory(context));
    }

    public static boolean isReportName(String name) {
        return ReportStore.isReportName(name);
    }

    /** Writes the run as a one-run report ("hb-java-20261214-103000-standard.json") and returns the file. */
    public static File save(Context context, BenchmarkRun run, String generator) throws IOException {
        return store(context).save(run, generator);
    }

    /** Saved reports, newest first. */
    public static List<File> list(Context context) {
        return store(context).list();
    }

    /** The saved report with this name, or null. */
    public static File find(Context context, String name) {
        return store(context).find(name);
    }

    public static void copy(File source, OutputStream destination) throws IOException {
        ReportStore.copy(source, destination);
    }
}
