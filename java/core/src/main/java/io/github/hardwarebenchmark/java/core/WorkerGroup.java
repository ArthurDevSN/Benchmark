package io.github.hardwarebenchmark.java.core;

import java.util.concurrent.BrokenBarrierException;
import java.util.concurrent.CyclicBarrier;
import java.util.concurrent.atomic.AtomicReference;

/**
 * Dedicated worker threads released together by a barrier. Each worker timestamps its own start and end, so the
 * measured interval (earliest start to latest end) excludes the synchronization itself. Java offers no thread
 * affinity without native code: workers are never pinned (the .NET engine pins them where the platform allows).
 */
public final class WorkerGroup implements AutoCloseable {
    public interface Work {
        long run(int index) throws Exception;
    }

    private final Thread[] threads;
    private final CyclicBarrier barrier;
    private final long[] results;
    private final long[] starts;
    private final long[] ends;
    private final AtomicReference<Throwable> error = new AtomicReference<>();
    private volatile Work work;
    private volatile boolean stopping;
    private boolean closed;

    public WorkerGroup(int count) {
        if (count < 1) {
            throw new IllegalArgumentException("count");
        }
        results = new long[count];
        starts = new long[count];
        ends = new long[count];
        barrier = new CyclicBarrier(count + 1);
        threads = new Thread[count];
        for (int i = 0; i < count; i++) {
            final int index = i;
            Thread thread = new Thread(() -> loop(index), "hb-worker-" + i);
            thread.setDaemon(true);
            thread.setPriority(Thread.NORM_PRIORITY);
            threads[i] = thread;
            thread.start();
        }
        run(index -> 0);
    }

    public int count() {
        return threads.length;
    }

    /** Results of the last run, one per worker. */
    public long[] results() {
        return results;
    }

    /** Runs the work on every worker and returns the elapsed nanoseconds (earliest start to latest end). */
    public long run(Work work) {
        if (closed) {
            throw new IllegalStateException("The worker group is closed.");
        }
        this.work = work;
        error.set(null);
        await();
        await();
        Throwable failure = error.get();
        if (failure != null) {
            if (failure instanceof RuntimeException) {
                throw (RuntimeException) failure;
            }
            if (failure instanceof Error) {
                throw (Error) failure;
            }
            throw new RuntimeException(failure);
        }
        long start = starts[0];
        long end = ends[0];
        for (int i = 1; i < threads.length; i++) {
            start = Math.min(start, starts[i]);
            end = Math.max(end, ends[i]);
        }
        return end - start;
    }

    private void loop(int index) {
        while (true) {
            if (!awaitWorker()) {
                return;
            }
            if (stopping) {
                return;
            }
            starts[index] = System.nanoTime();
            try {
                results[index] = work.run(index);
            } catch (Throwable t) {
                error.compareAndSet(null, t);
            }
            ends[index] = System.nanoTime();
            if (!awaitWorker()) {
                return;
            }
        }
    }

    private boolean awaitWorker() {
        try {
            barrier.await();
            return true;
        } catch (InterruptedException e) {
            Thread.currentThread().interrupt();
            return false;
        } catch (BrokenBarrierException e) {
            return false;
        }
    }

    private void await() {
        try {
            barrier.await();
        } catch (InterruptedException e) {
            Thread.currentThread().interrupt();
            throw new CancellationToken.CancelledException();
        } catch (BrokenBarrierException e) {
            throw new IllegalStateException("A worker thread stopped unexpectedly.", e);
        }
    }

    @Override
    public void close() {
        if (closed) {
            return;
        }
        closed = true;
        stopping = true;
        try {
            barrier.await();
        } catch (InterruptedException e) {
            Thread.currentThread().interrupt();
        } catch (BrokenBarrierException ignored) {
            // The workers are gone already.
        }
        for (Thread thread : threads) {
            try {
                thread.join(5000);
            } catch (InterruptedException e) {
                Thread.currentThread().interrupt();
                return;
            }
        }
    }
}
