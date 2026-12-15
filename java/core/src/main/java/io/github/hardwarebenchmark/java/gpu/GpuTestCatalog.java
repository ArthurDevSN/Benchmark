package io.github.hardwarebenchmark.java.gpu;

import java.util.ArrayList;
import java.util.Collections;
import java.util.List;
import java.util.function.Consumer;
import java.util.function.Supplier;

import io.github.hardwarebenchmark.java.core.BenchmarkCategory;
import io.github.hardwarebenchmark.java.core.BenchmarkTest;
import io.github.hardwarebenchmark.java.core.EngineEnvironment;
import io.github.hardwarebenchmark.java.core.MetricDirection;
import io.github.hardwarebenchmark.java.core.ScoreKind;
import io.github.hardwarebenchmark.java.core.TestDefinition;
import io.github.hardwarebenchmark.java.core.ThreadingMode;
import io.github.hardwarebenchmark.java.core.WorkloadClass;

/**
 * The GPU tests, with the ids, names and descriptions of the .NET engine. Scenes render offscreen at the user's preset
 * and resolution (both part of the comparability key); their scores are defined for {@link #SCORED_PRESET} at
 * {@link #SCORED_RESOLUTION} only. Compute tests have a fixed problem size. Every test is single-threaded on the CPU
 * side and portable (the same shaders everywhere).
 */
public final class GpuTestCatalog {
    /** Scene scores are computed for this preset only; other presets give informational results. */
    public static final GpuQualityPreset SCORED_PRESET = GpuQualityPreset.High;

    /** Scene scores are computed at this resolution only. */
    public static final GpuResolution SCORED_RESOLUTION = GpuResolution.FullHd1080;

    private GpuTestCatalog() {
    }

    /** The GPU tests of a run plus the conditions that apply to all of them. */
    public static final class Plan {
        public final List<BenchmarkTest> tests;
        public final List<String> warnings;
        public final GpuProbe.Result probe;

        Plan(List<BenchmarkTest> tests, List<String> warnings, GpuProbe.Result probe) {
            this.tests = Collections.unmodifiableList(tests);
            this.warnings = Collections.unmodifiableList(warnings);
            this.probe = probe;
        }
    }

    /**
     * Probes the driver once (cached) to decide availability; every test then opens its own context. The plan warns
     * when only a software or a virtual renderer is available.
     */
    public static Plan plan(EngineEnvironment environment, GpuTestOptions options, Consumer<String> log) {
        GpuProbe.Result probe = GpuProbe.probe(options.preferredApi);
        List<String> warnings = new ArrayList<>();
        GpuApiInfo info = probe.info;
        if (info != null) {
            log.accept("GPU: " + info.versionLabel() + ", renderer \"" + info.renderer + "\" (" + info.rendererClass + "), context " + info.platform);
            if (info.isSoftware()) {
                warnings.add(options.allowSoftwareRenderer
                        ? "The GPU tests use a software renderer (" + info.renderer + "): they measure the CPU, are labelled as software rendered and are not scored."
                        : "Only a software renderer is available (" + info.renderer + "): the GPU tests are not run unless software rendering is explicitly allowed.");
            } else if (info.rendererClass == GpuRendererClass.Virtual) {
                warnings.add("The GPU is virtual (" + info.renderer + "): results include the virtualization overhead.");
            }
        } else {
            log.accept("GPU: no context could be created (" + probe.error + ")");
        }
        return new Plan(create(environment, options, probe), warnings, probe);
    }

    public static List<BenchmarkTest> create(EngineEnvironment environment, GpuTestOptions options, GpuProbe.Result probe) {
        GpuQualityPreset preset = options.preset;
        List<BenchmarkTest> tests = new ArrayList<>();
        tests.add(scene("sprites", "2D sprites",
                "Thousands of rotating, tinted, alpha-blended sprites from a mipmapped texture atlas (texture sampling, blending, fill rate).",
                GpuFeature.GRAPHICS, options, probe, () -> new SpriteScene(preset)));
        tests.add(scene("lighting", "3D lighting",
                "Instanced spheres and tori lit per pixel by a sun and many coloured point lights (Blinn-Phong) with fog.",
                GpuFeature.GRAPHICS, options, probe, () -> new ObjectFieldScene(preset, ObjectFieldScene.Features.LIGHTING)));
        tests.add(scene("shadows", "3D shadows",
                "The lighting scene plus a directional shadow map pass filtered with percentage-closer filtering.",
                GpuFeature.GRAPHICS, options, probe, () -> new ObjectFieldScene(preset, ObjectFieldScene.Features.SHADOWS)));
        tests.add(scene("reflections", "3D reflections",
                "The lighting scene plus planar reflections: the field is rendered mirrored into a texture sampled by a rippled floor.",
                GpuFeature.GRAPHICS, options, probe, () -> new ObjectFieldScene(preset, ObjectFieldScene.Features.REFLECTIONS)));
        tests.add(scene("particles", "Particles",
                "Hundreds of thousands of camera-facing particles animated in the vertex shader and composited with additive blending.",
                GpuFeature.GRAPHICS, options, probe, () -> new ParticleScene(preset)));
        tests.add(scene("raytracing", "Shader ray tracing",
                "Ray tracing of spheres in a fragment shader with shadows and mirror bounces, checked against a CPU reference. Programmable shading, not hardware ray tracing.",
                GpuFeature.GRAPHICS, options, probe, () -> new RayTraceScene(preset)));
        tests.add(scene("tessellation", "Tessellation",
                "Terrain patches subdivided by the tessellation stages and displaced by fractal noise per generated vertex.",
                GpuFeature.TESSELLATION, options, probe, () -> new TerrainScene(preset)));
        tests.add(compute("gpu.compute.nbody", "Compute: N-body (FP32)", "Ginteractions/s", ScoreKind.GpuCompute,
                "All-pairs gravity step for " + NBodyWorkload.BODIES + " bodies in a compute shader (shared-memory tiles), checked against an FP64 CPU computation.",
                GpuFeature.COMPUTE, options, probe, NBodyWorkload::new));
        tests.add(compute("gpu.compute.bandwidth", "Compute: memory bandwidth", "GB/s", ScoreKind.GpuCompute,
                "Buffer-to-buffer copy by a compute shader with 16-byte accesses; bytes read plus bytes written.",
                GpuFeature.COMPUTE, options, probe, () -> new CopyBandwidthWorkload(environment.mobile)));
        tests.add(compute("gpu.transfer", "Host to GPU transfer", "GB/s", null,
                "64 MiB uploads through the driver; readback reported separately. Informational (bus or system-memory bound).",
                GpuFeature.GRAPHICS, options, probe, TransferWorkload::new));
        return tests;
    }

    private static BenchmarkTest scene(String key, String name, String description, GpuFeature feature, GpuTestOptions options,
            GpuProbe.Result probe, Supplier<GpuScene> scene) {
        return new GpuSceneTest(definition("gpu.scene." + key, name, "FPS", ScoreKind.Gpu, description), feature, options, probe, scene);
    }

    private static BenchmarkTest compute(String id, String name, String unit, ScoreKind scoreKind, String description,
            GpuFeature feature, GpuTestOptions options, GpuProbe.Result probe, Supplier<GpuComputeWorkload> workload) {
        return new GpuComputeTest(definition(id, name, unit, scoreKind, description), feature, options, probe, workload);
    }

    private static TestDefinition definition(String id, String name, String unit, ScoreKind scoreKind, String description) {
        return new TestDefinition(id, BenchmarkCategory.Gpu, name, unit, MetricDirection.HigherIsBetter, WorkloadClass.Portable,
                ThreadingMode.SingleThread, scoreKind, description);
    }
}
