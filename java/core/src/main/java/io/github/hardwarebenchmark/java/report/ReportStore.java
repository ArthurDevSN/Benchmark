package io.github.hardwarebenchmark.java.report;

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
 * Saved reports in one folder: every finished run is written as an hb-report file (the .NET app's report format,
 * importable there) named "hb-java-20261214-103000-standard.json".
 */
public final class ReportStore {
    /** File names the apps write (and the only names they serve or open). */
    private static final Pattern NAME = Pattern.compile("[A-Za-z0-9_-][A-Za-z0-9._-]{0,127}\\.json");

    private final File directory;

    public ReportStore(File directory) {
        this.directory = directory;
    }

    /** The folder, created when missing. */
    public File directory() throws IOException {
        if (!directory.isDirectory() && !directory.mkdirs() && !directory.isDirectory()) {
            throw new IOException("Could not create the folder " + directory.getPath() + ".");
        }
        return directory;
    }

    public static boolean isReportName(String name) {
        return name != null && NAME.matcher(name).matches();
    }

    /** Writes the run as a one-run report and returns the file (a temporary file renamed once complete). */
    public File save(BenchmarkRun run, String generator) throws IOException {
        String stamp = new SimpleDateFormat("yyyyMMdd-HHmmss", Locale.ROOT).format(new Date(run.startedAtMillis));
        String baseName = "hb-java-" + stamp + "-" + run.mode.name().toLowerCase(Locale.ROOT);
        File folder = directory();
        File file = new File(folder, baseName + ".json");
        for (int i = 2; file.exists(); i++) {
            file = new File(folder, baseName + "-" + i + ".json");
        }
        String document = ReportSerializer.write(Collections.singletonList(run), generator, System.currentTimeMillis());
        File temporary = new File(folder, file.getName() + ".tmp");
        try (FileOutputStream out = new FileOutputStream(temporary)) {
            out.write(document.getBytes(StandardCharsets.UTF_8));
            out.getFD().sync();
        } catch (IOException ex) {
            //noinspection ResultOfMethodCallIgnored
            temporary.delete();
            throw ex;
        }
        if (!temporary.renameTo(file)) {
            //noinspection ResultOfMethodCallIgnored
            temporary.delete();
            throw new IOException("Could not write " + file.getName() + ".");
        }
        return file;
    }

    /** Saved reports, newest first. */
    public List<File> list() {
        File[] files = directory.listFiles((dir, name) -> isReportName(name));
        if (files == null) {
            return Collections.emptyList();
        }
        List<File> list = new ArrayList<>(Arrays.asList(files));
        // Newest first: by modification time, then by name (the names carry the start time).
        Collections.sort(list, (a, b) -> {
            int byTime = Long.compare(b.lastModified(), a.lastModified());
            return byTime != 0 ? byTime : b.getName().compareTo(a.getName());
        });
        return list;
    }

    /** The saved report with this name, or null. */
    public File find(String name) {
        if (!isReportName(name)) {
            return null;
        }
        File file = new File(directory, name);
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
