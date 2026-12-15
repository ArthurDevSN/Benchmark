package io.github.hardwarebenchmark.java.cpu;

import io.github.hardwarebenchmark.java.core.ComputeKernel;
import io.github.hardwarebenchmark.java.core.KernelValidation;
import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.ExecutionException;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.Future;
import java.util.concurrent.atomic.AtomicInteger;

/**
 * N-Queens(11) backtracking split into the subproblems of the first two rows. Multi-threaded runs schedule the
 * subproblems dynamically over the calling thread plus (threads - 1) pool threads, like .NET's Parallel.For with
 * MaxDegreeOfParallelism.
 */
public final class NQueensKernel extends ComputeKernel {
    public static final int N = 11;
    public static final int EXPECTED_SOLUTIONS = 2680;
    private static final int ALL = (1 << N) - 1;

    private final int[] cols;
    private final int[] lds;
    private final int[] rds;
    private final long prefixNodes;
    private final int threads;
    private final ExecutorService pool;
    private final double workPerRepetition;
    private long lastSolutions;
    private long lastNodes;

    public NQueensKernel(int threads) {
        this.threads = threads;
        pool = threads > 1 ? Executors.newFixedThreadPool(threads - 1, runnable -> {
            Thread thread = new Thread(runnable, "hb-nqueens");
            thread.setDaemon(true);
            return thread;
        }) : null;
        List<int[]> list = new ArrayList<>();
        long prefix = 0;
        for (int c0 = 0; c0 < N; c0++) {
            int b0 = 1 << c0;
            prefix++;
            int cols = b0;
            int ld = b0 << 1;
            int rd = b0 >>> 1;
            int avail = ~(cols | ld | rd) & ALL;
            while (avail != 0) {
                int b1 = avail & -avail;
                avail ^= b1;
                prefix++;
                list.add(new int[] {cols | b1, ((ld | b1) << 1) & ALL, (rd | b1) >>> 1});
            }
        }
        cols = new int[list.size()];
        lds = new int[list.size()];
        rds = new int[list.size()];
        for (int i = 0; i < list.size(); i++) {
            cols[i] = list.get(i)[0];
            lds[i] = list.get(i)[1];
            rds[i] = list.get(i)[2];
        }
        prefixNodes = prefix;
        knownAnswer = KnownAnswers.NQUEENS;
        long[] nodes = {prefixNodes};
        for (int i = 0; i < cols.length; i++) {
            count(cols[i], lds[i], rds[i], nodes);
        }
        workPerRepetition = nodes[0];
    }

    @Override
    public double workPerRepetition() {
        return workPerRepetition;
    }

    @Override
    protected long runOnce() {
        long solutions = 0;
        long nodes = prefixNodes;
        if (pool == null) {
            long[] counter = {0};
            for (int i = 0; i < cols.length; i++) {
                solutions += count(cols[i], lds[i], rds[i], counter);
            }
            nodes += counter[0];
        } else {
            AtomicInteger next = new AtomicInteger();
            List<Future<long[]>> futures = new ArrayList<>(threads - 1);
            for (int t = 0; t < threads - 1; t++) {
                futures.add(pool.submit(() -> solveRange(next)));
            }
            long[] own = solveRange(next);
            solutions += own[0];
            nodes += own[1];
            for (Future<long[]> future : futures) {
                long[] part = join(future);
                solutions += part[0];
                nodes += part[1];
            }
        }
        lastSolutions = solutions;
        lastNodes = nodes;
        return mix(solutions, nodes);
    }

    private long[] solveRange(AtomicInteger next) {
        long solutions = 0;
        long[] nodes = {0};
        int i;
        while ((i = next.getAndIncrement()) < cols.length) {
            solutions += count(cols[i], lds[i], rds[i], nodes);
        }
        return new long[] {solutions, nodes[0]};
    }

    private static long[] join(Future<long[]> future) {
        try {
            return future.get();
        } catch (InterruptedException e) {
            Thread.currentThread().interrupt();
            throw new IllegalStateException(e);
        } catch (ExecutionException e) {
            throw new IllegalStateException(e.getCause());
        }
    }

    private static long count(int cols, int ld, int rd, long[] nodes) {
        if (cols == ALL) {
            return 1;
        }
        long count = 0;
        int avail = ~(cols | ld | rd) & ALL;
        while (avail != 0) {
            int bit = avail & -avail;
            avail ^= bit;
            nodes[0]++;
            count += count(cols | bit, ((ld | bit) << 1) & ALL, (rd | bit) >>> 1, nodes);
        }
        return count;
    }

    @Override
    public KernelValidation validateOutput() {
        return lastSolutions == EXPECTED_SOLUTIONS && lastNodes == (long) workPerRepetition
                ? KernelValidation.PASSED
                : KernelValidation.failed("N-Queens(" + N + ") found " + lastSolutions + " solutions (expected " + EXPECTED_SOLUTIONS + ").");
    }

    @Override
    public void close() {
        if (pool != null) {
            pool.shutdownNow();
        }
    }
}
