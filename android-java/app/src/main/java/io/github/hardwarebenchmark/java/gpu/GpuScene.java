package io.github.hardwarebenchmark.java.gpu;

import java.util.Map;

/**
 * A deterministic animated scene. {@link #render} records the commands of one frame into the render target; the
 * content of frame n depends on n only (animation advances 1/60 s per frame), so any frame can be reproduced exactly
 * for validation.
 */
interface GpuScene extends AutoCloseable {
    /** Compiles the programs and creates the static resources. Untimed. */
    void initialize(GpuDevice device, RenderTarget target);

    void render(int frame);

    /** Workload details recorded with the result (instance counts, shadow map size...). */
    Map<String, String> info();

    /** Minimum fraction of pixels a correct frame covers (an almost empty frame means nothing was rendered). */
    double minimumCoverage();

    /**
     * Independent check of a captured frame against a CPU reference, when the scene has one (ray tracing). Null = no
     * reference: the frame is only checked for determinism and coverage.
     */
    default SceneCheck verify(FrameCapture capture, int frame) {
        return null;
    }

    @Override
    void close();

    /** Result of {@link #verify}: the sampled pixels matched the reference within the tolerance, or not. */
    final class SceneCheck {
        final boolean passed;
        final String message;

        SceneCheck(boolean passed, String message) {
            this.passed = passed;
            this.message = message;
        }
    }
}
