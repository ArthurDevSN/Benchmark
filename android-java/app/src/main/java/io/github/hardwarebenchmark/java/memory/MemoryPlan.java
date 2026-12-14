package io.github.hardwarebenchmark.java.memory;

import io.github.hardwarebenchmark.java.core.EngineEnvironment;
import io.github.hardwarebenchmark.java.core.ExecutionProfile;
import java.util.Locale;

/**
 * Safe memory sizing, the .NET MemoryPlan plus one Java limit: memory tests never allocate more than the budget, the
 * smaller of a platform cap (512 MiB on mobile), 25 % of the available physical memory and, because the buffers are
 * Java arrays, 60 % of the Java heap that is free (the heap limit is {@code largeHeap}'s, typically 512 MiB).
 */
public final class MemoryPlan {
    public static final long DESKTOP_CAP_BYTES = 2L << 30;
    public static final long MOBILE_CAP_BYTES = 512L << 20;
    public static final long MINIMUM_DRAM_WORKING_SET_BYTES = 256L << 20;
    public static final long MINIMUM_BUDGET_BYTES = 64L << 20;
    public static final int CACHE_MULTIPLE = 4;
    public static final double HEAP_SHARE = 0.6;

    public final long budgetBytes;
    public final long dramWorkingSetBytes;
    public final long sweepMaxBytes;
    public final Long lastLevelCacheBytes;
    public final String cacheWarning;
    public final String budgetSource;

    private MemoryPlan(long budgetBytes, long dramWorkingSetBytes, long sweepMaxBytes, Long lastLevelCacheBytes,
            String cacheWarning, String budgetSource) {
        this.budgetBytes = budgetBytes;
        this.dramWorkingSetBytes = dramWorkingSetBytes;
        this.sweepMaxBytes = sweepMaxBytes;
        this.lastLevelCacheBytes = lastLevelCacheBytes;
        this.cacheWarning = cacheWarning;
        this.budgetSource = budgetSource;
    }

    public boolean isSufficient() {
        return budgetBytes >= MINIMUM_BUDGET_BYTES;
    }

    public String insufficientReason() {
        return String.format(Locale.ROOT, "Not enough free memory to run memory tests safely (budget %d MiB, minimum %d MiB).",
                budgetBytes >> 20, MINIMUM_BUDGET_BYTES >> 20);
    }

    /** @param freeHeapBytes free room in the Java heap (after a garbage collection); negative when unlimited. */
    public static MemoryPlan create(EngineEnvironment environment, ExecutionProfile profile, long freeHeapBytes) {
        long cap = environment.mobile ? MOBILE_CAP_BYTES : DESKTOP_CAP_BYTES;
        long budget;
        String source;
        Long available = environment.availableMemoryBytes;
        if (available != null && available > 0) {
            budget = Math.min(cap, available / 4);
            source = "25 % of available memory";
        } else if (environment.totalMemoryBytes > 0) {
            budget = Math.min(cap, environment.totalMemoryBytes / 8);
            source = "12.5 % of total memory (available memory unknown)";
        } else {
            budget = Math.min(cap, MINIMUM_DRAM_WORKING_SET_BYTES);
            source = "fallback (memory size unknown)";
        }
        if (budget == cap) {
            source = environment.mobile ? "mobile cap" : "desktop cap";
        }
        if (freeHeapBytes >= 0) {
            long heapBudget = (long) (freeHeapBytes * HEAP_SHARE);
            if (heapBudget < budget) {
                budget = heapBudget;
                source = "60 % of free Java heap";
            }
        }
        budget = roundDown(budget, 4L << 20);

        Long llc = environment.caches.lastLevelBytes();
        long target = Math.max(MINIMUM_DRAM_WORKING_SET_BYTES, (llc != null ? llc : 0) * CACHE_MULTIPLE);
        long workingSet = roundDown(Math.min(budget, target), 4L << 20);

        String warning = null;
        if (llc == null) {
            warning = "Cache sizes are unknown; the DRAM working set uses the 256 MiB default.";
        } else if (workingSet < llc * 2) {
            warning = String.format(Locale.ROOT,
                    "The memory budget (%d MiB) is less than twice the last-level cache (%d MiB): results may include cache hits.",
                    workingSet >> 20, llc >> 20);
        }
        return new MemoryPlan(budget, workingSet, Math.min(profile.memorySweepMaxBytes, budget), llc, warning, source);
    }

    static long roundDown(long value, long multiple) {
        return value / multiple * multiple;
    }
}
