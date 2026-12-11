using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Engine.Abstractions;
using HardwareBenchmark.Engine.Gpu.Compute;
using HardwareBenchmark.Engine.Gpu.Context;
using HardwareBenchmark.Engine.Gpu.Scenes;

namespace HardwareBenchmark.Engine.Gpu.Tests;

/// <summary>
/// The GPU tests. Scenes render offscreen at the user's preset and resolution (both part of the comparability key);
/// their scores are defined for <see cref="ScoredPreset"/> at <see cref="ScoredResolution"/> only. Compute tests have
/// a fixed problem size. Every test is single-threaded on the CPU side and portable (the same shaders everywhere).
/// </summary>
public static class GpuTestCatalog
{
    /// <summary>Scene scores are computed for this preset only; other presets give informational results.</summary>
    public const GpuQualityPreset ScoredPreset = GpuQualityPreset.High;

    /// <summary>Scene scores are computed at this resolution only.</summary>
    public const GpuResolution ScoredResolution = GpuResolution.FullHd1080;

    private sealed record Entry(TestDefinition Definition, GpuFeature Feature, Func<GpuTestOptions, EngineEnvironment, Func<IGpuScene>>? Scene, Func<EngineEnvironment, Func<IGpuComputeWorkload>>? Workload);

    private static readonly Entry[] Entries =
    [
        Scene("sprites", "2D sprites", "Thousands of rotating, tinted, alpha-blended sprites from a mipmapped texture atlas (texture sampling, blending, fill rate).",
            GpuFeature.Graphics, (o, _) => () => new SpriteScene(o.Preset)),
        Scene("lighting", "3D lighting", "Instanced spheres and tori lit per pixel by a sun and many coloured point lights (Blinn-Phong) with fog.",
            GpuFeature.Graphics, (o, _) => () => new ObjectFieldScene(o.Preset, ObjectFieldFeatures.Lighting)),
        Scene("shadows", "3D shadows", "The lighting scene plus a directional shadow map pass filtered with percentage-closer filtering.",
            GpuFeature.Graphics, (o, _) => () => new ObjectFieldScene(o.Preset, ObjectFieldFeatures.Shadows)),
        Scene("reflections", "3D reflections", "The lighting scene plus planar reflections: the field is rendered mirrored into a texture sampled by a rippled floor.",
            GpuFeature.Graphics, (o, _) => () => new ObjectFieldScene(o.Preset, ObjectFieldFeatures.Reflections)),
        Scene("particles", "Particles", "Hundreds of thousands of camera-facing particles animated in the vertex shader and composited with additive blending.",
            GpuFeature.Graphics, (o, _) => () => new ParticleScene(o.Preset)),
        Scene("raytracing", "Shader ray tracing", "Ray tracing of spheres in a fragment shader with shadows and mirror bounces, checked against a CPU reference. Programmable shading, not hardware ray tracing.",
            GpuFeature.Graphics, (o, _) => () => new RayTraceScene(o.Preset)),
        Scene("tessellation", "Tessellation", "Terrain patches subdivided by the tessellation stages and displaced by fractal noise per generated vertex.",
            GpuFeature.Tessellation, (o, _) => () => new TerrainScene(o.Preset)),
        Compute("gpu.compute.nbody", "Compute: N-body (FP32)", "Ginteractions/s", ScoreKind.GpuCompute,
            $"All-pairs gravity step for {NBodyWorkload.Bodies} bodies in a compute shader (shared-memory tiles), checked against an FP64 CPU computation.",
            GpuFeature.Compute, _ => () => new NBodyWorkload()),
        Compute("gpu.compute.bandwidth", "Compute: memory bandwidth", "GB/s", ScoreKind.GpuCompute,
            "Buffer-to-buffer copy by a compute shader with 16-byte accesses; bytes read plus bytes written.",
            GpuFeature.Compute, e => () => new CopyBandwidthWorkload(e.IsMobile)),
        Compute("gpu.transfer", "Host to GPU transfer", "GB/s", null,
            "64 MiB uploads through the driver; readback reported separately. Informational (bus or system-memory bound).",
            GpuFeature.Graphics, _ => () => new TransferWorkload()),
    ];

    public static IReadOnlyList<TestDefinition> Definitions { get; } = [.. Entries.Select(e => e.Definition)];

    /// <summary>Creates the tests. <paramref name="probe"/> decides availability; each run opens its own context.</summary>
    public static IReadOnlyList<IBenchmarkTest> Create(EngineEnvironment environment, GpuTestOptions options, GpuProbeResult probe, GpuApi? api)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(probe);
        var tests = new List<IBenchmarkTest>(Entries.Length);
        foreach (var entry in Entries)
        {
            tests.Add(entry.Scene is { } scene
                ? new GpuSceneTest(entry.Definition, entry.Feature, options, probe, api, scene(options, environment))
                : new GpuComputeTest(entry.Definition, entry.Feature, options, probe, api, entry.Workload!(environment)));
        }

        return tests;
    }

    private static Entry Scene(string key, string name, string description, GpuFeature feature, Func<GpuTestOptions, EngineEnvironment, Func<IGpuScene>> scene) =>
        new(Definition($"gpu.scene.{key}", name, "FPS", ScoreKind.Gpu, description), feature, scene, null);

    private static Entry Compute(string id, string name, string unit, ScoreKind? scoreKind, string description, GpuFeature feature, Func<EngineEnvironment, Func<IGpuComputeWorkload>> workload) =>
        new(Definition(id, name, unit, scoreKind, description), feature, null, workload);

    private static TestDefinition Definition(string id, string name, string unit, ScoreKind? scoreKind, string description) => new()
    {
        Id = id,
        Version = 1,
        Category = BenchmarkCategory.Gpu,
        Name = name,
        Unit = unit,
        Direction = MetricDirection.HigherIsBetter,
        Class = WorkloadClass.Portable,
        Threading = ThreadingMode.SingleThread,
        ScoreKind = scoreKind,
        Description = description,
    };
}
