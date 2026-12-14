package io.github.hardwarebenchmark.java.cpu;

/** Checksums of one repetition, identical to the .NET engine's (the JVM unit tests check each one). */
final class KnownAnswers {
    static final long INTEGER = 0xCC8ED865CA53E39AL;
    static final long COMPRESSION = 0x8EB8555973DD6753L;
    static final long SORT = 0xA34264D24A4E854BL;
    static final long IMAGE = 0xAD79A3C08A17AAEFL;
    static final long NQUEENS = 0xA0BDEEB98394F4E4L;
    /** Floating point: a mismatch only marks the result Unverified (determinism is still checked). */
    static final long RAY_TRACER = 0xFE7F300CC91601F0L;

    private KnownAnswers() {
    }
}
