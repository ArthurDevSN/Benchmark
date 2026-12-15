package io.github.hardwarebenchmark.java.gpu;

/** No usable OpenGL ES context could be created (missing driver, unsupported configuration...). */
public final class GpuUnavailableException extends Exception {
    public GpuUnavailableException(String message) {
        super(message);
    }

    public GpuUnavailableException(String message, Throwable cause) {
        super(message, cause);
    }
}
