package io.github.hardwarebenchmark.java.desktop.platform;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.IOException;
import java.io.InputStream;
import java.nio.charset.Charset;
import java.nio.charset.StandardCharsets;
import java.util.Arrays;
import java.util.List;
import java.util.concurrent.TimeUnit;

/**
 * Runs the operating system's own tools (sysctl, system_profiler, PowerShell...) to read what the JDK does not
 * expose. Commands are absolute paths or system tools, run without a shell, with a timeout; any failure gives null.
 */
public final class Commands {
    private Commands() {
    }

    /** Standard output of a command (UTF-8), or null when it cannot run, fails or times out. */
    public static String run(long timeoutMillis, String... command) {
        return run(timeoutMillis, StandardCharsets.UTF_8, command);
    }

    public static String run(long timeoutMillis, Charset charset, String... command) {
        return run(timeoutMillis, charset, Arrays.asList(command));
    }

    public static String run(long timeoutMillis, Charset charset, List<String> command) {
        Process process;
        try {
            ProcessBuilder builder = new ProcessBuilder(command);
            builder.redirectError(ProcessBuilder.Redirect.DISCARD);
            builder.redirectInput(ProcessBuilder.Redirect.from(nullDevice()));
            process = builder.start();
        } catch (IOException | RuntimeException e) {
            return null;
        }
        Reader reader = new Reader(process.getInputStream());
        reader.start();
        try {
            if (!process.waitFor(timeoutMillis, TimeUnit.MILLISECONDS)) {
                process.destroyForcibly();
                return null;
            }
            reader.join(Math.max(1000, timeoutMillis / 4));
        } catch (InterruptedException e) {
            process.destroyForcibly();
            Thread.currentThread().interrupt();
            return null;
        }
        if (process.exitValue() != 0) {
            return null;
        }
        byte[] output = reader.bytes();
        return output == null ? null : new String(output, charset);
    }

    /** Whether an executable exists at that absolute path. */
    public static boolean exists(String path) {
        File file = new File(path);
        return file.isFile() && file.canExecute();
    }

    private static File nullDevice() {
        return new File(HostOs.current() == HostOs.WINDOWS ? "NUL" : "/dev/null");
    }

    /** Drains the output while the command runs (a full pipe would block it). */
    private static final class Reader extends Thread {
        private final InputStream stream;
        private final ByteArrayOutputStream buffer = new ByteArrayOutputStream();
        private volatile boolean complete;

        Reader(InputStream stream) {
            super("command-output");
            this.stream = stream;
            setDaemon(true);
        }

        @Override
        public void run() {
            byte[] chunk = new byte[8192];
            try (InputStream input = stream) {
                int read;
                while ((read = input.read(chunk)) > 0) {
                    synchronized (buffer) {
                        buffer.write(chunk, 0, read);
                    }
                }
                complete = true;
            } catch (IOException ignored) {
                // Incomplete output is not used.
            }
        }

        byte[] bytes() {
            if (!complete) {
                return null;
            }
            synchronized (buffer) {
                return buffer.toByteArray();
            }
        }
    }
}
