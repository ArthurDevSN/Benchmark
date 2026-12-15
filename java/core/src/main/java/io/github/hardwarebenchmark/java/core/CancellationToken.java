package io.github.hardwarebenchmark.java.core;

/** Cooperative cancellation shared by the UI and the workers. */
public final class CancellationToken {
    public static final CancellationToken NONE = new CancellationToken();

    private volatile boolean cancelled;

    public void cancel() {
        if (this != NONE) {
            cancelled = true;
        }
    }

    public boolean isCancellationRequested() {
        return cancelled;
    }

    public void throwIfCancellationRequested() {
        if (cancelled) {
            throw new CancelledException();
        }
    }

    /** Thrown when the run is cancelled; never reported as a test failure. */
    public static final class CancelledException extends RuntimeException {
        public CancelledException() {
            super("The run was cancelled.");
        }
    }
}
