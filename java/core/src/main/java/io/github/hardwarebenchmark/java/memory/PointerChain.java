package io.github.hardwarebenchmark.java.memory;

import io.github.hardwarebenchmark.java.core.CancellationToken;
import io.github.hardwarebenchmark.java.core.DeterministicRandom;
import io.github.hardwarebenchmark.java.core.KernelValidation;

/**
 * A single random cycle through every 64-byte slot of a buffer (the .NET PointerChain, same shuffle and seed). Java has
 * no pointers: the first int of each 16-int slot holds the array index of the next slot, so each hop is one dependent
 * load ({@code p = chain[p]}). The random order defeats hardware prefetchers; TLB misses are part of the result.
 */
public final class PointerChain {
    public static final int SLOT_BYTES = 64;
    private static final int SLOT_INTS = SLOT_BYTES / 4;

    private final int[] chain;
    public final long slots;
    public final int start;

    public PointerChain(long bytes, long seed, CancellationToken token) {
        long count = Math.max(2, bytes / SLOT_BYTES);
        if (count * SLOT_INTS > Integer.MAX_VALUE - 16) {
            throw new IllegalArgumentException("Pointer chain too large.");
        }
        slots = count;
        int n = (int) count;
        chain = new int[n * SLOT_INTS];
        int[] order = new int[n];
        for (int i = 0; i < n; i++) {
            order[i] = i;
        }
        // Fisher-Yates shuffle; visiting the shuffled order cyclically yields exactly one cycle.
        DeterministicRandom random = new DeterministicRandom(seed);
        for (int i = n - 1; i > 0; i--) {
            if ((i & 0xFFFFF) == 0) {
                token.throwIfCancellationRequested();
            }
            int j = random.nextInt(i + 1);
            int t = order[i];
            order[i] = order[j];
            order[j] = t;
        }
        for (int k = 0; k < n; k++) {
            chain[order[k] * SLOT_INTS] = order[(k + 1) % n] * SLOT_INTS;
        }
        start = order[0] * SLOT_INTS;
    }

    public long bytes() {
        return slots * SLOT_BYTES;
    }

    /** Follows {@code hops} links (rounded up to a multiple of 16) from {@code position}. */
    public int chase(int position, long hops) {
        final int[] c = chain;
        int p = position;
        for (long h = 0; h < hops; h += 16) {
            p = c[p];
            p = c[p];
            p = c[p];
            p = c[p];
            p = c[p];
            p = c[p];
            p = c[p];
            p = c[p];
            p = c[p];
            p = c[p];
            p = c[p];
            p = c[p];
            p = c[p];
            p = c[p];
            p = c[p];
            p = c[p];
        }
        return p;
    }

    /** Checks that every slot points to a distinct slot start (the chain is intact). */
    public KernelValidation validate(int position) {
        if (!isSlot(position)) {
            return KernelValidation.failed("The pointer chase left the buffer (memory corruption).");
        }
        long[] seen = new long[(int) ((slots + 63) / 64)];
        for (long s = 0; s < slots; s++) {
            int target = chain[(int) (s * SLOT_INTS)];
            if (!isSlot(target)) {
                return KernelValidation.failed("Slot " + s + " holds an invalid pointer (memory corruption).");
            }
            int index = target / SLOT_INTS;
            long bit = 1L << (index & 63);
            if ((seen[index >> 6] & bit) != 0) {
                return KernelValidation.failed("Slot " + index + " is referenced twice (memory corruption).");
            }
            seen[index >> 6] |= bit;
        }
        return KernelValidation.PASSED;
    }

    private boolean isSlot(int position) {
        return position >= 0 && position < chain.length && position % SLOT_INTS == 0;
    }
}
