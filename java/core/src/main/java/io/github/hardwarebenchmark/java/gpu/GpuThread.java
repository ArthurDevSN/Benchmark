package io.github.hardwarebenchmark.java.gpu;

import java.util.Locale;
import java.util.concurrent.Callable;

/**
 * OpenGL ES contexts belong to one thread at a time: every GPU workload runs on its own dedicated thread, creates its
 * context there and destroys it there before the thread ends.
 */
final class GpuThread {
    private GpuThread() {
    }

    /**
     * Runs {@code body} on a new thread and waits for it ({@code timeoutMillis} = 0: no limit). A driver that hangs
     * cannot be interrupted: after the timeout the (daemon) thread is abandoned and an exception is thrown.
     */
    static <T> T run(String name, Callable<T> body, long timeoutMillis) throws Exception {
        final Object[] result = new Object[1];
        final Throwable[] failure = new Throwable[1];
        Thread thread = new Thread(() -> {
            try {
                result[0] = body.call();
            } catch (Throwable t) {
                failure[0] = t;
            }
        }, name);
        thread.setDaemon(true);
        thread.start();
        if (timeoutMillis > 0) {
            thread.join(timeoutMillis);
            if (thread.isAlive()) {
                throw new GpuWorkloadException(String.format(Locale.ROOT,
                        "The graphics driver did not answer within %.0f s.", timeoutMillis / 1000.0));
            }
        } else {
            thread.join();
        }

        Throwable error = failure[0];
        if (error instanceof Exception) {
            throw (Exception) error;
        }
        if (error instanceof Error) {
            throw (Error) error;
        }
        @SuppressWarnings("unchecked")
        T value = (T) result[0];
        return value;
    }
}
