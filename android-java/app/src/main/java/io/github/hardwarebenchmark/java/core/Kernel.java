package io.github.hardwarebenchmark.java.core;

/** A unit of measured work: runs a number of repetitions and returns a checksum of the results. */
public interface Kernel extends AutoCloseable {
    /** Work of one repetition in the base quantity of the result unit (operations, bytes, rays...). */
    double workPerRepetition();

    long execute(int repetitions, CancellationToken token);

    KernelValidation validateChecksum(long checksum, int repetitions);

    KernelValidation validateOutput();

    @Override
    default void close() {
    }
}
