package io.github.hardwarebenchmark.java.cpu;

import io.github.hardwarebenchmark.java.core.ComputeKernel;
import io.github.hardwarebenchmark.java.core.Hashing;
import io.github.hardwarebenchmark.java.core.KernelValidation;
import java.util.Arrays;

/** Compress + decompress round trip of a 1 MiB text-like corpus. */
public final class CompressionKernel extends ComputeKernel {
    public static final int CORPUS_SIZE = 1 << 20;

    private final byte[] input;
    private final byte[] compressed;
    private final byte[] restored;
    private final int[] table = new int[1 << 16];

    public CompressionKernel() {
        input = LzCodec.buildCorpus(CORPUS_SIZE, 0xC0A9);
        compressed = new byte[LzCodec.maxCompressedSize(CORPUS_SIZE)];
        restored = new byte[CORPUS_SIZE];
        knownAnswer = KnownAnswers.COMPRESSION;
    }

    @Override
    public double workPerRepetition() {
        return CORPUS_SIZE;
    }

    @Override
    protected long runOnce() {
        int size = LzCodec.compress(input, compressed, table);
        int restoredLength = LzCodec.decompress(compressed, size, restored);
        return mix(mix(size, restoredLength), Hashing.wordHash(compressed, 0, Math.min(size, 4096)));
    }

    @Override
    public KernelValidation validateOutput() {
        return Arrays.equals(restored, input)
                ? KernelValidation.PASSED
                : KernelValidation.failed("Decompressed data differs from the original corpus.");
    }
}
