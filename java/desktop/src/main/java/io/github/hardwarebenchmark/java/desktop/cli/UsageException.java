package io.github.hardwarebenchmark.java.desktop.cli;

/** A command-line usage error: printed with the help hint, exit code 2. */
public final class UsageException extends Exception {
    private static final long serialVersionUID = 1L;

    public UsageException(String message) {
        super(message);
    }
}
