package io.github.hardwarebenchmark.java.memory;

import io.github.hardwarebenchmark.java.core.CancellationToken;
import io.github.hardwarebenchmark.java.core.ComputeKernel;
import io.github.hardwarebenchmark.java.core.DeterministicRandom;
import io.github.hardwarebenchmark.java.core.Hashing;
import io.github.hardwarebenchmark.java.core.KernelValidation;

/** The .NET memory kernels on Java arrays: same patterns, seeds, known answers and validations. */
public final class MemoryKernels {
    private MemoryKernels() {
    }

    /** Sequential read bandwidth: eight accumulators; each repetition reads the whole buffer once. */
    public static final class Read extends ComputeKernel {
        private long[] data;
        private final double work;

        public Read(long bytes) {
            bytes = WordPattern.alignBytes(bytes);
            data = WordPattern.allocateWords(bytes);
            WordPattern.writePass(data, 0);
            knownAnswer = WordPattern.expectedSum(data.length);
            work = bytes;
        }

        @Override
        public double workPerRepetition() {
            return work;
        }

        @Override
        protected long runOnce() {
            return WordPattern.readPasses(data, 1);
        }

        @Override
        public void close() {
            data = null;
        }
    }

    /**
     * Sequential write bandwidth with regular stores. Every repetition writes a different pattern generation; the
     * final content is verified untimed.
     */
    public static final class Write extends ComputeKernel {
        private long[] data;
        private final double work;
        private long generation;

        public Write(long bytes) {
            bytes = WordPattern.alignBytes(bytes);
            data = WordPattern.allocateWords(bytes);
            WordPattern.writePass(data, 0);
            work = bytes;
        }

        @Override
        public double workPerRepetition() {
            return work;
        }

        @Override
        protected long runOnce() {
            generation++;
            WordPattern.writePass(data, generation);
            return data.length;
        }

        @Override
        public KernelValidation validateOutput() {
            long expected = WordPattern.expectedSum(data.length, generation);
            long actual = WordPattern.scalarSum(data);
            return actual == expected
                    ? KernelValidation.PASSED
                    : KernelValidation.failed("Written data does not match the pattern (sum 0x" + Hashing.hex16(actual)
                            + ", expected 0x" + Hashing.hex16(expected) + ").");
        }

        @Override
        public void close() {
            data = null;
        }
    }

    /** Copy throughput: bytes copied per second (each byte is read once and written once). */
    public static final class Copy extends ComputeKernel {
        private long[] source;
        private long[] destination;
        private final double work;

        /** @param bytesPerBuffer size of the source (and of the destination). */
        public Copy(long bytesPerBuffer) {
            bytesPerBuffer = WordPattern.alignBytes(bytesPerBuffer);
            source = WordPattern.allocateWords(bytesPerBuffer);
            destination = WordPattern.allocateWords(bytesPerBuffer);
            WordPattern.writePass(source, 0);
            WordPattern.writePass(destination, 1);
            work = bytesPerBuffer;
        }

        @Override
        public double workPerRepetition() {
            return work;
        }

        @Override
        protected long runOnce() {
            WordPattern.copyPass(source, destination);
            return source.length;
        }

        @Override
        public KernelValidation validateOutput() {
            for (int i = 0; i < source.length; i++) {
                long difference = source[i] ^ destination[i];
                if (difference != 0) {
                    long offset = (i * 8L) + (Long.numberOfTrailingZeros(difference) / 8);
                    return KernelValidation.failed("Copied data differs from the source near offset " + offset + ".");
                }
            }
            return KernelValidation.PASSED;
        }

        @Override
        public void close() {
            source = null;
            destination = null;
        }
    }

    /** Random access latency over a buffer larger than the caches (time per dependent load). */
    public static final class Latency extends ComputeKernel {
        public static final int HOPS_PER_REPETITION = 1 << 20;
        public static final long SEED = 0x1A7E0C1A1A7E0C1AL;

        private PointerChain chain;
        private int position;

        public Latency(long bytes, CancellationToken token) {
            chain = new PointerChain(bytes, SEED, token);
            position = chain.start;
        }

        @Override
        public double workPerRepetition() {
            return HOPS_PER_REPETITION;
        }

        /** The walk continues across repetitions, so no slot is revisited before the whole buffer is. */
        @Override
        protected long runOnce() {
            position = chain.chase(position, HOPS_PER_REPETITION);
            return HOPS_PER_REPETITION;
        }

        @Override
        public KernelValidation validateOutput() {
            return chain.validate(position);
        }

        @Override
        public void close() {
            chain = null;
        }
    }

    /**
     * Independent random 64-bit reads (throughput, not latency): many misses are in flight at once. The sum of the
     * loaded values is known in advance: table[i] = i·K, so Σ table[idx] = K · Σ idx.
     */
    public static final class RandomRead extends ComputeKernel {
        public static final int READS_PER_REPETITION = 1 << 20;
        private static final long LCG_MULTIPLIER = 6364136223846793005L;
        private static final long LCG_INCREMENT = 1442695040888963407L;
        private static final long SEED = 0x0DDBA11C0FFEE000L;

        private long[] table;

        public RandomRead(long bytes) {
            bytes = WordPattern.alignBytes(bytes);
            table = WordPattern.allocateWords(bytes);
            WordPattern.writePass(table, 0);
            long words = table.length;
            long x = SEED;
            long indexSum = 0;
            for (int r = 0; r < READS_PER_REPETITION; r++) {
                x = (x * LCG_MULTIPLIER) + LCG_INCREMENT;
                indexSum += ((x >>> 32) * words) >>> 32;
            }
            knownAnswer = indexSum * WordPattern.K;
        }

        @Override
        public double workPerRepetition() {
            return READS_PER_REPETITION;
        }

        @Override
        protected long runOnce() {
            final long[] t = table;
            final long words = t.length;
            long x = SEED;
            long sum = 0;
            for (int r = 0; r < READS_PER_REPETITION; r++) {
                x = (x * LCG_MULTIPLIER) + LCG_INCREMENT;
                sum += t[(int) (((x >>> 32) * words) >>> 32)];
            }
            return sum;
        }

        @Override
        public void close() {
            table = null;
        }
    }

    /**
     * Deterministic allocation trace (the .NET AllocationTrace): a ring of live blocks where each operation releases
     * one block and allocates a new one of a log-uniform size between 16 bytes and 32 KiB.
     */
    static final class AllocationTrace {
        static final int LIVE_BLOCKS = 4096;
        static final int OPERATIONS_PER_REPETITION = 1 << 16;
        static final int MAX_BLOCK_BYTES = 32 * 1024;

        final int[] sizes = new int[OPERATIONS_PER_REPETITION];
        final int[] slotIndexes = new int[OPERATIONS_PER_REPETITION];
        final long sizeSum;

        AllocationTrace(long seed) {
            DeterministicRandom random = new DeterministicRandom(seed);
            long sum = 0;
            for (int i = 0; i < OPERATIONS_PER_REPETITION; i++) {
                int baseSize = 16 << random.nextInt(11);
                sizes[i] = baseSize + random.nextInt(baseSize);
                slotIndexes[i] = random.nextInt(LIVE_BLOCKS);
                sum += sizes[i];
            }
            sizeSum = sum;
        }
    }

    /**
     * Managed allocation throughput: {@code new byte[n]} objects kept in a ring and reclaimed by ART's garbage
     * collector. The result includes the cost of the collections the trace triggers (measured on purpose).
     */
    public static final class ManagedAllocation extends ComputeKernel {
        private final AllocationTrace trace = new AllocationTrace(0xA110C0002L);
        private final byte[][] live = new byte[AllocationTrace.LIVE_BLOCKS][];

        public ManagedAllocation() {
            knownAnswer = trace.sizeSum;
        }

        @Override
        public double workPerRepetition() {
            return AllocationTrace.OPERATIONS_PER_REPETITION;
        }

        @Override
        protected long runOnce() {
            long sum = 0;
            final int[] sizes = trace.sizes;
            final int[] slots = trace.slotIndexes;
            for (int i = 0; i < sizes.length; i++) {
                int size = sizes[i];
                byte[] block = new byte[size];
                block[0] = (byte) i;
                block[size - 1] = (byte) i;
                live[slots[i]] = block;
                sum += block.length;
            }
            return sum;
        }

        @Override
        public void close() {
            java.util.Arrays.fill(live, null);
        }
    }
}
