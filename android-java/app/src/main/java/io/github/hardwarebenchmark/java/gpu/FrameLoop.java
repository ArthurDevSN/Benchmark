package io.github.hardwarebenchmark.java.gpu;

import android.opengl.GLES20;
import android.opengl.GLES30;

import java.util.Arrays;
import java.util.Locale;
import java.util.function.DoubleConsumer;
import java.util.function.IntConsumer;

import io.github.hardwarebenchmark.java.core.CancellationToken;

/**
 * Frame pacing: each frame is followed by a fence; at most {@link #MAX_FRAMES_IN_FLIGHT} frames are queued, so the CPU
 * records frame n+1 while the GPU executes frame n (like a game) without letting the driver buffer an unbounded
 * number of frames. A frame's time is the interval between the completion of its fence and the previous one, which is
 * the GPU-bound frame rate when the GPU is the bottleneck. Nothing is presented, so VSync never limits the rate.
 * <p>Only intervals measured with the pipeline full are recorded: frames keep flowing from the warm-up into the
 * measured phase, and the frames still in flight when the measured phase ends are drained without being recorded.
 */
final class FrameLoop {
    static final int MAX_FRAMES_IN_FLIGHT = 2;

    private FrameLoop() {
    }

    /** Measurement settings of one GPU workload (derived from the execution profile). */
    static final class Settings {
        final double warmUpSeconds;
        final double durationSeconds;

        /** The measured phase continues past the duration until this many frames completed (or the time limit). */
        final int minFrames;

        /** A frame that is not finished after this long is treated as a driver hang. */
        final double frameTimeoutSeconds = 120;

        Settings(double warmUpSeconds, double durationSeconds, int minFrames) {
            this.warmUpSeconds = warmUpSeconds;
            this.durationSeconds = durationSeconds;
            this.minFrames = minFrames;
        }

        /** Hard limit of the measured phase, for renderers that need seconds per frame. */
        double timeLimitSeconds() {
            return durationSeconds * 3 + 10;
        }
    }

    /** Completion intervals of the measured frames. */
    static final class Times {
        final double[] seconds;
        final int warmUpFrames;
        final double warmUpSeconds;
        final double measuredSeconds;

        /** The measured phase ended at the time limit before reaching the minimum frame count. */
        final boolean stoppedByTimeLimit;

        Times(double[] seconds, int warmUpFrames, double warmUpSeconds, double measuredSeconds, boolean stoppedByTimeLimit) {
            this.seconds = seconds;
            this.warmUpFrames = warmUpFrames;
            this.warmUpSeconds = warmUpSeconds;
            this.measuredSeconds = measuredSeconds;
            this.stoppedByTimeLimit = stoppedByTimeLimit;
        }
    }

    /** @param render records the commands of frame n (a pure function of n). */
    static Times run(IntConsumer render, Settings settings, DoubleConsumer progress, CancellationToken token) {
        FenceQueue fences = new FenceQueue((long) (settings.frameTimeoutSeconds * 1e9), token);
        try {
            // Warm-up: shader compilation on first use, clock ramp-up, driver caches. At least two frames, unless a
            // single frame already takes twice the warm-up time (software rendering of large frames).
            long warmStart = System.nanoTime();
            int warmFrames = 0;
            while (warmFrames < 1 || elapsed(warmStart) < settings.warmUpSeconds
                    || (warmFrames < 2 && elapsed(warmStart) < settings.warmUpSeconds * 2)) {
                token.throwIfCancellationRequested();
                render.accept(warmFrames++);
                fences.push();
                while (fences.count() >= MAX_FRAMES_IN_FLIGHT) {
                    fences.waitOldest();
                }
                progress.accept(0.15 * Math.min(1, elapsed(warmStart) / settings.warmUpSeconds));
            }
            double warmSeconds = elapsed(warmStart);

            // Measured phase: the animation restarts at frame 0 so every device measures the same frame sequence. The
            // warm-up frames still in flight complete first; their completions only start the clock.
            int pendingWarmUp = fences.count();
            double[] times = new double[4096];
            int recorded = 0;
            long clock = System.nanoTime();
            long last = pendingWarmUp == 0 ? System.nanoTime() : Long.MIN_VALUE;
            int frame = 0;
            boolean limited = false;
            while (true) {
                token.throwIfCancellationRequested();
                render.accept(frame++);
                fences.push();
                while (fences.count() >= MAX_FRAMES_IN_FLIGHT) {
                    long completed = fences.waitOldest();
                    if (pendingWarmUp > 0) {
                        pendingWarmUp--;
                    } else if (last != Long.MIN_VALUE) {
                        if (recorded == times.length) {
                            times = Arrays.copyOf(times, times.length * 2);
                        }
                        times[recorded++] = (completed - last) / 1e9;
                    }
                    last = completed;
                }

                double measured = elapsed(clock);
                progress.accept(0.15 + 0.85 * Math.min(1, measured / settings.durationSeconds));
                if (measured >= settings.durationSeconds && recorded >= settings.minFrames) {
                    break;
                }

                // At least one interval is always recorded (each frame is still bounded by the hang timeout).
                if (measured >= settings.timeLimitSeconds() && recorded > 0) {
                    limited = recorded < settings.minFrames;
                    break;
                }
            }

            // Frames still in flight complete without anything queued behind them: not a steady-state interval.
            while (fences.count() > 0) {
                fences.waitOldest();
            }

            double[] seconds = Arrays.copyOf(times, recorded);
            double total = 0;
            for (double value : seconds) {
                total += value;
            }
            return new Times(seconds, warmFrames, warmSeconds, total, limited);
        } finally {
            fences.clear();
        }
    }

    /** Blocks until every command submitted so far has completed (outside the measured intervals). */
    static void finish() {
        GLES20.glFinish();
    }

    private static double elapsed(long start) {
        return (System.nanoTime() - start) / 1e9;
    }

    /**
     * Fences of submitted frames, oldest first. Waiting is done in 50 ms slices so cancellation is observed while the
     * GPU works; a frame that never completes is reported as a driver hang instead of blocking forever.
     */
    private static final class FenceQueue {
        private static final long WAIT_SLICE_NANOSECONDS = 50_000_000L;
        private final long timeoutNanos;
        private final CancellationToken token;
        private final long[] fences = new long[MAX_FRAMES_IN_FLIGHT + 1];
        private int head;
        private int count;

        FenceQueue(long timeoutNanos, CancellationToken token) {
            this.timeoutNanos = timeoutNanos;
            this.token = token;
        }

        int count() {
            return count;
        }

        void push() {
            fences[(head + count) % fences.length] = GLES30.glFenceSync(GLES30.GL_SYNC_GPU_COMMANDS_COMPLETE, 0);
            count++;
            GLES20.glFlush();
        }

        /** Waits for the oldest fence and returns the time at which its completion was observed. */
        long waitOldest() {
            long fence = fences[head];
            head = (head + 1) % fences.length;
            count--;
            try {
                long start = System.nanoTime();
                int flags = GLES30.GL_SYNC_FLUSH_COMMANDS_BIT;
                while (true) {
                    int status = GLES30.glClientWaitSync(fence, flags, WAIT_SLICE_NANOSECONDS);
                    if (status == GLES30.GL_ALREADY_SIGNALED || status == GLES30.GL_CONDITION_SATISFIED) {
                        return System.nanoTime();
                    }
                    if (status != GLES30.GL_TIMEOUT_EXPIRED) {
                        throw new GpuWorkloadException("Waiting for the GPU failed (" + GlNames.of(status) + ").");
                    }
                    token.throwIfCancellationRequested();
                    if (System.nanoTime() - start > timeoutNanos) {
                        throw new GpuWorkloadException(String.format(Locale.ROOT,
                                "The GPU did not finish a frame within %.0f s (driver hang, or a workload far beyond this renderer).",
                                timeoutNanos / 1e9));
                    }
                    flags = 0;
                }
            } finally {
                GLES30.glDeleteSync(fence);
            }
        }

        void clear() {
            while (count > 0) {
                GLES30.glDeleteSync(fences[head]);
                head = (head + 1) % fences.length;
                count--;
            }
        }
    }
}
