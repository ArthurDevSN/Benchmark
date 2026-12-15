package io.github.hardwarebenchmark.java.run;

import io.github.hardwarebenchmark.java.core.BenchmarkCategory;
import io.github.hardwarebenchmark.java.core.BenchmarkMode;
import io.github.hardwarebenchmark.java.gpu.GpuTestOptions;
import io.github.hardwarebenchmark.java.storage.StorageTestOptions;

import java.util.ArrayList;
import java.util.Collections;
import java.util.EnumSet;
import java.util.List;
import java.util.Set;

/** What to run. Categories always run in the order CPU, GPU, memory, storage, whatever order they are given in. */
public final class BenchmarkRequest {
    public final Set<BenchmarkCategory> categories;
    public final BenchmarkMode mode;
    public final GpuTestOptions gpu;
    /** Target folder, file size and cache bypass of the storage tests. */
    public final StorageTestOptions storage;
    /** Worker threads of multi-threaded tests; null = every logical processor. */
    public final Integer threads;
    /** Only tests whose id starts with one of these prefixes run (empty = all). */
    public final List<String> testFilter;
    public final String notes;

    /** @param useDirectIo bypass the OS page cache in the storage tests where the platform allows it */
    public BenchmarkRequest(Set<BenchmarkCategory> categories, BenchmarkMode mode, GpuTestOptions gpu, boolean useDirectIo, Integer threads,
            List<String> testFilter, String notes) {
        this(categories, mode, gpu, StorageTestOptions.withDirectIo(useDirectIo), threads, testFilter, notes);
    }

    public BenchmarkRequest(Set<BenchmarkCategory> categories, BenchmarkMode mode, GpuTestOptions gpu, StorageTestOptions storage, Integer threads,
            List<String> testFilter, String notes) {
        if (categories == null || categories.isEmpty()) {
            throw new IllegalArgumentException("At least one category is required.");
        }
        this.categories = Collections.unmodifiableSet(EnumSet.copyOf(categories));
        this.mode = mode;
        this.gpu = gpu != null ? gpu : GpuTestOptions.defaults();
        this.storage = storage != null ? storage : StorageTestOptions.defaults();
        this.threads = threads;
        this.testFilter = testFilter == null ? Collections.emptyList() : Collections.unmodifiableList(new ArrayList<>(testFilter));
        this.notes = notes;
    }

    public static BenchmarkRequest of(Set<BenchmarkCategory> categories, BenchmarkMode mode, GpuTestOptions gpu) {
        return new BenchmarkRequest(categories, mode, gpu, true, null, null, null);
    }
}
