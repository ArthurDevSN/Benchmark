package io.github.hardwarebenchmark.java.export;

import android.content.Context;

import io.github.hardwarebenchmark.java.report.ReportSerializer;
import io.github.hardwarebenchmark.java.run.BenchmarkRun;

import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.nio.charset.StandardCharsets;
import java.text.SimpleDateFormat;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collections;
import java.util.Date;
import java.util.List;
import java.util.Locale;
import java.util.regex.Pattern;

/**
 * Saved reports: every finished run is written as an hb-report file (the .NET app's report format, importable
 * there) in the app's results folder, Android/data/io.github.hardwarebenchmark.java/files/results.
 */
public final class ReportFiles {
    /** File names this app writes (and the only names the report provider serves). */
    private static final Pattern NAME = Pattern.compile("[A-Za-z0-9_-][A-Za-z0-9._-]{0,127}\\.json");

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

    public static boolean isReportName(String name) {
        return name != null && NAME.matcher(name).matches();
    }

    /** Writes the run as a one-run report ("hb-java-20261214-103000-standard.json") and returns the file. */
    public static File save(Context context, BenchmarkRun run, String generator) throws IOException {
        String stamp = new SimpleDateFormat("yyyyMMdd-HHmmss", Locale.ROOT).format(new Date(run.startedAtMillis));
        String baseName = "hb-java-" + stamp + "-" + run.mode.name().toLowerCase(Locale.ROOT);
        File directory = directory(context);
        File file = new File(directory, baseName + ".json");
        for (int i = 2; file.exists(); i++) {
            file = new File(directory, baseName + "-" + i + ".json");
        }
        String document = ReportSerializer.write(Collections.singletonList(run), generator, System.currentTimeMillis());
        File temporary = new File(directory, file.getName() + ".tmp");
        try (FileOutputStream out = new FileOutputStream(temporary)) {
            out.write(document.getBytes(StandardCharsets.UTF_8));
            out.getFD().sync();
        }
        if (!temporary.renameTo(file)) {
            //noinspection ResultOfMethodCallIgnored
            temporary.delete();
            throw new IOException("Could not write " + file.getName() + ".");
        }
        return file;
    }

    /** Saved reports, newest first. */
    public static List<File> list(Context context) {
        File[] files = directory(context).listFiles((dir, name) -> isReportName(name));
        if (files == null) {
            return Collections.emptyList();
        }
        List<File> list = new ArrayList<>(Arrays.asList(files));
        Collections.sort(list, (a, b) -> b.getName().compareTo(a.getName()));
        return list;
    }

    /** The saved report with this name, or null. */
    public static File find(Context context, String name) {
        if (!isReportName(name)) {
            return null;
        }
        File file = new File(directory(context), name);
        return file.isFile() ? file : null;
    }

    public static void copy(File source, OutputStream destination) throws IOException {
        byte[] buffer = new byte[65536];
        try (InputStream in = new FileInputStream(source)) {
            int read;
            while ((read = in.read(buffer)) > 0) {
                destination.write(buffer, 0, read);
            }
        }
        destination.flush();
    }
}
