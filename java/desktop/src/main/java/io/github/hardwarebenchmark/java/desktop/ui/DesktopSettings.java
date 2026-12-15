package io.github.hardwarebenchmark.java.desktop.ui;

import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.InputStreamReader;
import java.io.OutputStream;
import java.io.OutputStreamWriter;
import java.io.Reader;
import java.io.Writer;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.StandardCopyOption;
import java.util.Properties;

/** The window's options (mode, categories, GPU, storage, language), kept in settings.properties in the data folder. */
final class DesktopSettings {
    private final File file;
    private final Properties values = new Properties();

    private DesktopSettings(File file) {
        this.file = file;
    }

    /** The saved options, or none when the file is missing or unreadable. */
    static DesktopSettings load(File dataDirectory) {
        DesktopSettings settings = new DesktopSettings(new File(dataDirectory, "settings.properties"));
        if (settings.file.isFile()) {
            try (InputStream in = new FileInputStream(settings.file); Reader reader = new InputStreamReader(in, StandardCharsets.UTF_8)) {
                settings.values.load(reader);
            } catch (IOException | IllegalArgumentException ignored) {
                // A damaged file: the defaults are used and the next save replaces it.
            }
        }
        return settings;
    }

    String get(String key) {
        return values.getProperty(key);
    }

    boolean getBoolean(String key, boolean fallback) {
        String value = values.getProperty(key);
        return value == null ? fallback : Boolean.parseBoolean(value);
    }

    <T extends Enum<T>> T getEnum(String key, Class<T> type, T fallback) {
        String name = values.getProperty(key);
        if (name != null) {
            try {
                return Enum.valueOf(type, name);
            } catch (IllegalArgumentException ignored) {
                // an option of an older version
            }
        }
        return fallback;
    }

    void set(String key, String value) {
        if (value == null) {
            values.remove(key);
        } else {
            values.setProperty(key, value);
        }
    }

    void set(String key, boolean value) {
        values.setProperty(key, Boolean.toString(value));
    }

    /** Writes the file through a temporary one; an error is returned (the options then live until the window closes). */
    String save() {
        File directory = file.getParentFile();
        if (directory != null && !directory.isDirectory() && !directory.mkdirs() && !directory.isDirectory()) {
            return "Could not create " + directory.getPath() + ".";
        }
        File temporary = new File(file.getPath() + ".tmp");
        try (OutputStream out = new FileOutputStream(temporary); Writer writer = new OutputStreamWriter(out, StandardCharsets.UTF_8)) {
            values.store(writer, "HardwareBenchmark Java");
        } catch (IOException ex) {
            //noinspection ResultOfMethodCallIgnored
            temporary.delete();
            return ex.getMessage();
        }
        try {
            Files.move(temporary.toPath(), file.toPath(), StandardCopyOption.REPLACE_EXISTING);
            return null;
        } catch (IOException ex) {
            //noinspection ResultOfMethodCallIgnored
            temporary.delete();
            return ex.getMessage();
        }
    }
}
