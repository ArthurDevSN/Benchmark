using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.Engine.Abstractions;
using HardwareBenchmark.Engine.Gpu;
using HardwareBenchmark.Engine.Gpu.Compute;
using HardwareBenchmark.Engine.Gpu.Context;
using HardwareBenchmark.Engine.Gpu.Rendering;
using HardwareBenchmark.Engine.Gpu.Scenes;
using HardwareBenchmark.Engine.Gpu.Stress;
using HardwareBenchmark.Engine.Gpu.Tests;

namespace HardwareBenchmark.EngineTests.Gpu;

/// <summary>
/// The real scenes, compute workloads, tests and stress load against a live driver (Mesa llvmpipe on machines without
/// a GPU). Small frames and short durations keep the suite fast; the work definitions are the real ones.
/// </summary>
[Collection("gpu")]
public sealed class GpuLiveTests
{
    private static readonly ExecutionProfile ShortProfile = ExecutionProfile.Quick with
    {
        GpuWarmUp = TimeSpan.FromMilliseconds(100),
        GpuTestDuration = TimeSpan.FromMilliseconds(400),
    };

    public static TheoryData<string, GpuApi> SceneCases()
    {
        var data = new TheoryData<string, GpuApi>();
        foreach (var api in new[] { GpuApi.OpenGL, GpuApi.OpenGLES })
        {
            foreach (var scene in new[] { "sprites", "lighting", "shadows", "reflections", "particles", "raytracing", "tessellation" })
            {
                data.Add(scene, api);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(SceneCases))]
    public void Scene_RendersTheSameFrameTwice_AndCoversTheImage(string name, GpuApi api)
    {
        var probe = LiveGpu.RequireContext(api);
        Assert.SkipWhen(name == "tessellation" && !probe.Info!.SupportsTessellation, $"{probe.Info!.VersionLabel} has no tessellation shaders.");

        var (first, second, coverage, minimum, check) = LiveGpu.Run(device =>
        {
            using var target = RenderTarget.Create(device, 320, 180);
            using var scene = CreateScene(name);
            scene.Initialize(device, target);
            scene.Render(GpuSceneTest.ValidationFrame);
            var a = target.Capture();
            scene.Render(3);
            scene.Render(GpuSceneTest.ValidationFrame);
            var b = target.Capture();
            device.CheckError("rendering");
            return (a.Hash, b.Hash, a.Coverage, scene.MinimumCoverage, scene.Verify(a, GpuSceneTest.ValidationFrame));
        }, api);

        Assert.Equal(first, second);
        Assert.True(coverage >= minimum, $"coverage {coverage:P1} < {minimum:P0}");
        if (name == "raytracing")
        {
            Assert.NotNull(check);
            Assert.True(check.Passed, check.Message);
        }
    }

    [Theory]
    [InlineData("nbody")]
    [InlineData("bandwidth")]
    [InlineData("transfer")]
    public void ComputeWorkload_FirstStepMatchesTheReference(string name)
    {
        var probe = LiveGpu.RequireContext();
        Assert.SkipWhen(name != "transfer" && !probe.Info!.SupportsCompute, $"{probe.Info!.VersionLabel} has no compute shaders.");

        var (status, message, hash, again) = LiveGpu.Run(device =>
        {
            using IGpuComputeWorkload workload = name switch
            {
                "nbody" => new NBodyWorkload(),
                "bandwidth" => new CopyBandwidthWorkload(mobile: true),
                _ => new TransferWorkload(),
            };
            workload.Initialize(device);
            workload.Reset();
            workload.Step();
            FrameLoop.Finish(device.Gl);
            var check = workload.Validate();
            workload.Reset();
            workload.Step();
            FrameLoop.Finish(device.Gl);
            return (check.Status, check.Message, check.Hash, workload.Validate().Hash);
        });

        Assert.True(status == ValidationStatus.Passed, message);
        Assert.Equal(hash, again);
    }

    [Fact]
    public async Task SceneTest_ProducesLabelledFrameMetrics()
    {
        var probe = LiveGpu.RequireContext();
        var options = new GpuTestOptions { Preset = GpuQualityPreset.Low, Resolution = GpuResolution.Hd720, AllowSoftwareRenderer = true };
        var test = GpuTestCatalog.Create(EngineEnvironment.Detect(), options, probe, null).Single(t => t.Definition.Id == "gpu.scene.raytracing");

        var result = await test.RunAsync(Context(options, CancellationToken.None));

        Assert.Equal(TestOutcome.Completed, result.Outcome);
        Assert.Equal(ValidationStatus.Passed, result.Validation);
        Assert.True(result.Value > 0);
        Assert.Equal(ShortProfile.Iterations, result.Samples.Count);
        Assert.Equal("Low", result.Parameters["preset"]);
        Assert.Equal("1280x720", result.Parameters["resolution"]);
        Assert.Equal(probe.Info!.RendererClass.ToString().ToLowerInvariant(), result.Parameters["renderer"]);
        Assert.Equal(probe.Info.VersionLabel, result.Info["api"]);
        Assert.Contains(result.SecondaryMetrics, m => m.Key == "fps.average");
        Assert.Contains(result.Series, s => s.Key == "frametimes");

        // Low at 720p is not the scored configuration, and software renderers are never scored.
        Assert.Null(result.ScoreKind);
        Assert.False(result.IsScorable);
    }

    [Fact]
    public async Task ComputeTest_ReportsThroughputInTheDefinitionUnit()
    {
        var probe = LiveGpu.RequireContext();
        Assert.SkipWhen(!probe.Info!.SupportsCompute, $"{probe.Info.VersionLabel} has no compute shaders.");
        var options = new GpuTestOptions { AllowSoftwareRenderer = true };
        var test = GpuTestCatalog.Create(EngineEnvironment.Detect(), options, probe, null).Single(t => t.Definition.Id == "gpu.compute.nbody");

        var result = await test.RunAsync(Context(options, CancellationToken.None));

        Assert.Equal(TestOutcome.Completed, result.Outcome);
        Assert.Equal(ValidationStatus.Passed, result.Validation);
        Assert.Equal("Ginteractions/s", result.Unit);
        Assert.Equal(NBodyWorkload.Bodies.ToString(System.Globalization.CultureInfo.InvariantCulture), result.Parameters["bodies"]);
        Assert.Contains(result.SecondaryMetrics, m => m.Key == "gflops" && Math.Abs(m.Value - (result.Value * 20)) < 1e-6 * m.Value);
        Assert.Equal(probe.Info.IsSoftware ? null : (ScoreKind?)ScoreKind.GpuCompute, result.ScoreKind);
    }

    [Fact]
    public void SoftwareRenderer_IsRefusedUnlessAllowed()
    {
        var probe = LiveGpu.RequireContext();
        Assert.SkipUnless(probe.Info!.IsSoftware, "The driver is not a software renderer.");
        var test = GpuTestCatalog.Create(EngineEnvironment.Detect(), new GpuTestOptions(), probe, null)[0];

        var availability = test.CheckAvailability(EngineEnvironment.Detect());

        Assert.False(availability.IsSupported);
        Assert.Contains("software", availability.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SceneTest_StopsPromptlyWhenCancelled()
    {
        var probe = LiveGpu.RequireContext();
        var options = new GpuTestOptions { Preset = GpuQualityPreset.Low, Resolution = GpuResolution.Hd720, AllowSoftwareRenderer = true };
        var test = GpuTestCatalog.Create(EngineEnvironment.Detect(), options, probe, null).Single(t => t.Definition.Id == "gpu.scene.sprites");
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        var context = new TestExecutionContext
        {
            Profile = ShortProfile with { GpuTestDuration = TimeSpan.FromMinutes(5) },
            Environment = EngineEnvironment.Detect(),
            Gpu = options,
            CancellationToken = cancellation.Token,
        };
        var watch = System.Diagnostics.Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => test.RunAsync(context));

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15), $"cancellation took {watch.Elapsed}");
    }

    [Fact]
    public async Task StressWorkload_RendersAndVerifiesFrames()
    {
        var probe = LiveGpu.RequireContext();
        var source = new GpuStressWorkloadSource();
        var options = new StressWorkloadOptions
        {
            Threads = 1,
            Gpu = new GpuTestOptions { Preset = GpuQualityPreset.Low, Resolution = GpuResolution.Hd720, AllowSoftwareRenderer = true },
        };
        Assert.True(source.CheckAvailability(EngineEnvironment.Detect(), options).IsSupported);
        Assert.Equal(!probe.Info!.IsSoftware, source.CheckAvailability(EngineEnvironment.Detect(), options with { Gpu = options.Gpu with { AllowSoftwareRenderer = false } }).IsSupported);

        using var workload = source.Create(options, EngineEnvironment.Detect());
        using var stop = new CancellationTokenSource();
        workload.Start(stop.Token);
        await Task.Delay(TimeSpan.FromSeconds(1.5), TestContext.Current.CancellationToken);
        var counters = workload.ReadCounters();
        await stop.CancelAsync();
        await workload.Completion.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.True(counters.Work > 0, "no frame completed");
        Assert.Equal(0, workload.ReadCounters().Errors);
        Assert.True(workload.Info.ContainsKey("referenceFrameHash"));
        Assert.Equal(probe.Info.IsSoftware, workload.Warnings.Count > 0);
    }

    private static TestExecutionContext Context(GpuTestOptions options, CancellationToken cancellationToken) => new()
    {
        Profile = ShortProfile,
        Environment = EngineEnvironment.Detect(),
        Gpu = options,
        CancellationToken = cancellationToken,
    };

    private static IGpuScene CreateScene(string name) => name switch
    {
        "sprites" => new SpriteScene(GpuQualityPreset.Low),
        "lighting" => new ObjectFieldScene(GpuQualityPreset.Low, ObjectFieldFeatures.Lighting),
        "shadows" => new ObjectFieldScene(GpuQualityPreset.Low, ObjectFieldFeatures.Shadows),
        "reflections" => new ObjectFieldScene(GpuQualityPreset.Low, ObjectFieldFeatures.Reflections),
        "particles" => new ParticleScene(GpuQualityPreset.Low),
        "raytracing" => new RayTraceScene(GpuQualityPreset.Low),
        "tessellation" => new TerrainScene(GpuQualityPreset.Low),
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
    };
}
