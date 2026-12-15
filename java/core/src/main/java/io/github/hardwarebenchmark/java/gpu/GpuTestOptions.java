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

    /**
     * The graphics API to use, or null to let the platform choose (OpenGL first on desktops, OpenGL ES on Android).
     * An explicit API is never replaced by another one: measuring OpenGL when OpenGL ES was asked for would mislabel
     * the result.
     */
    public final GpuApi preferredApi;

    public GpuTestOptions(GpuQualityPreset preset, GpuResolution resolution, boolean allowSoftwareRenderer) {
        this(preset, resolution, allowSoftwareRenderer, null);
    }

    public GpuTestOptions(GpuQualityPreset preset, GpuResolution resolution, boolean allowSoftwareRenderer, GpuApi preferredApi) {
        this.preset = preset;
        this.resolution = resolution;
        this.allowSoftwareRenderer = allowSoftwareRenderer;
        this.preferredApi = preferredApi;
    }

    public static GpuTestOptions defaults() {
        return new GpuTestOptions(GpuQualityPreset.High, GpuResolution.FullHd1080, false);
    }
}
