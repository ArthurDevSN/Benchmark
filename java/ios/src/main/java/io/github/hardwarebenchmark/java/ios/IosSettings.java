package io.github.hardwarebenchmark.java.ios;

import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.util.Properties;

/**
 * The run options the user chose last (mode, categories, cache bypass), kept in a small file of the app's data
 * folder. A file instead of NSUserDefaults: the app then needs no declared reason to use it.
 */
public final class IosSettings {
    private final File file;
    private final Properties values = new Properties();

    IosSettings(File file) {
        this.file = file;
        if (file.isFile()) {
            try (InputStream input = new FileInputStream(file)) {
                values.load(input);
            } catch (IOException | IllegalArgumentException e) {
                values.clear();
            }
        }
    }

    public synchronized String get(String key) {
        return values.getProperty(key);
    }

    public synchronized boolean getBoolean(String key, boolean fallback) {
        String value = values.getProperty(key);
        return value == null ? fallback : Boolean.parseBoolean(value);
    }

    public synchronized void put(String key, String value) {
        if (value == null) {
            values.remove(key);
        } else {
            values.setProperty(key, value);
        }
    }

    /** Writes the file (a new file renamed over the old one, so that a crash never leaves half a file). */
    public synchronized void save() {
        File folder = file.getParentFile();
        if (folder != null && !folder.isDirectory() && !folder.mkdirs()) {
            return;
        }
        File next = new File(file.getPath() + ".new");
        try {
            try (OutputStream output = new FileOutputStream(next)) {
                values.store(output, "HardwareBenchmark Java (iOS)");
            }
            if (!next.renameTo(file)) {
                next.delete();
            }
        } catch (IOException e) {
            next.delete();
        }
    }
}
