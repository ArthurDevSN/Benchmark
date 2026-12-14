package io.github.hardwarebenchmark.java.gpu;

/** A graphics workload cannot run as defined (shader rejected, resource allocation failed...). */
public final class GpuWorkloadException extends RuntimeException {
    public GpuWorkloadException(String message) {
        super(message);
    }

    public GpuWorkloadException(String message, Throwable cause) {
        super(message, cause);
    }
}
