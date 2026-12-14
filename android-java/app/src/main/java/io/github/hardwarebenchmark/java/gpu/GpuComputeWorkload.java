package io.github.hardwarebenchmark.java.gpu;

import java.util.List;
import java.util.Map;

import io.github.hardwarebenchmark.java.core.CancellationToken;
import io.github.hardwarebenchmark.java.core.SecondaryMetric;
import io.github.hardwarebenchmark.java.core.ValidationStatus;

/**
 * A GPU workload measured in steps rather than frames (compute dispatches, transfers). The test batches several steps
 * between fences so that the synchronization cost stays negligible.
 */
interface GpuComputeWorkload extends AutoCloseable {
    Map<String, String> info();

    /** Parameters that define the work (part of the comparability key), for example the body count. */
    Map<String, String> parameters();

    /** Work of one step, in the base quantity of the result unit (interactions, bytes...). */
    double workPerStep();

    /** Divisor from work per second to the result unit (1e9 for "G.../s" and GB/s). */
    double unitDivisor();

    /** Creates the programs and buffers. Untimed. */
    void initialize(GpuDevice device);

    /** Restores the initial data, so that validation always starts from the same state. */
    void reset();

    /** Records one step (no synchronization). */
    void step();

    /** Checks the state after {@link #reset} + one {@link #step} (the GPU has finished). Untimed. */
    ComputeCheck validate();

    /** Additional metrics measured or derived after the main measurement (untimed for the main metric). */
    List<SecondaryMetric> extraMetrics(double primaryValue, CancellationToken token);

    @Override
    void close();

    /** Outcome of {@link #validate}; the hash is identical before and after the measurement when the GPU is deterministic. */
    final class ComputeCheck {
        final ValidationStatus status;
        final String message;
        final String hash;

        ComputeCheck(ValidationStatus status, String message, String hash) {
            this.status = status;
            this.message = message;
            this.hash = hash;
        }
    }
}
