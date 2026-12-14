package io.github.hardwarebenchmark.java.gpu;

/** GPU benchmark options. Preset and resolution are part of the comparability key of every GPU result. */
public final class GpuTestOptions {
    public final GpuQualityPreset preset;
    public final GpuResolution resolution;

    /**
     * Run the GPU workloads even when only a software renderer is available. Off by default: a software renderer
     * measures the CPU. When allowed, results are labelled as software rendered and never scored.
     */
    public final boolean allowSoftwareRenderer;

    public GpuTestOptions(GpuQualityPreset preset, GpuResolution resolution, boolean allowSoftwareRenderer) {
        this.preset = preset;
        this.resolution = resolution;
        this.allowSoftwareRenderer = allowSoftwareRenderer;
    }

    public static GpuTestOptions defaults() {
        return new GpuTestOptions(GpuQualityPreset.High, GpuResolution.FullHd1080, false);
    }
}
