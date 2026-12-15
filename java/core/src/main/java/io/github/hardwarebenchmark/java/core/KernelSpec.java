package io.github.hardwarebenchmark.java.core;

import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

/** How a kernel test is built and measured. */
public final class KernelSpec {
    /** IndependentCopies: one kernel per thread. SharedWork: one kernel that parallelizes internally. */
    public enum Parallelism { IndependentCopies, SharedWork }

    public interface Factory {
        Kernel create(CreationContext context);
    }

    public static final class CreationContext {
        public final int workerIndex;
        public final int workerCount;
        public final int threads;
        public final CancellationToken token;

        public CreationContext(int workerIndex, int workerCount, int threads, CancellationToken token) {
            this.workerIndex = workerIndex;
            this.workerCount = workerCount;
            this.threads = threads;
            this.token = token;
        }
    }

    public final Factory factory;
    public Parallelism parallelism = Parallelism.IndependentCopies;
    public double unitDivisor = 1.0;
    /** When set, the value is time per unit of work (seconds / work × scale) instead of work per time. */
    public Double timePerUnitScale;
    public boolean allocatesByDesign;
    public final Map<String, String> parameters = new LinkedHashMap<>();
    public final Map<String, String> info = new LinkedHashMap<>();
    public final List<String> warnings = new ArrayList<>();

    public KernelSpec(Factory factory) {
        this.factory = factory;
    }
}
