using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Engine.Abstractions;
using HardwareBenchmark.Engine.Gpu;
using HardwareBenchmark.Engine.Gpu.Context;
using HardwareBenchmark.Engine.Gpu.Rendering;
using HardwareBenchmark.Engine.Gpu.Tests;

namespace HardwareBenchmark.EngineTests.Gpu;

/// <summary>GPU engine logic that needs no graphics driver: statistics, classification, availability, catalog.</summary>
public sealed class GpuLogicTests
{
    [Fact]
    public void FrameStatistics_GroupsFramesIntoIterations_AndComputesLows()
    {
        var frames = Enumerable.Repeat(0.010, 100).ToArray();
        frames[60] = 0.040;

        var statistics = FrameStatistics.Compute(frames, iterations: 4);

        Assert.Equal(4, statistics.IterationRates.Count);
        Assert.Equal(100, statistics.IterationRates[0], 9);
        Assert.Equal(25 / 0.28, statistics.IterationRates[2], 9);
        Assert.Equal(100 / 1.03, statistics.AverageRate, 9);
        Assert.Equal(10, statistics.P50Ms, 9);
        Assert.Equal(40, statistics.MaxMs, 9);
        Assert.Equal(25, statistics.OnePercentLow!.Value, 9);
        Assert.Null(statistics.PointOnePercentLow);
        Assert.DoesNotContain(statistics.FrameMetrics(), m => m.Key == "frametime.p999");
    }

    [Fact]
    public void FrameStatistics_ReportsLowsOnlyWithEnoughFrames()
    {
        var few = FrameStatistics.Compute(Enumerable.Repeat(0.016, 99).ToArray(), 3);
        var many = FrameStatistics.Compute(Enumerable.Repeat(0.016, 1000).ToArray(), 3);

        Assert.Null(few.OnePercentLow);
        Assert.NotNull(many.OnePercentLow);
        Assert.NotNull(many.PointOnePercentLow);
        Assert.Contains(many.FrameMetrics(), m => m.Key == "frametime.p999");
    }

    [Fact]
    public void FrameStatistics_SeriesKeepsTheSlowestFrameOfEachBucket()
    {
        var frames = Enumerable.Repeat(0.005, 2000).ToArray();
        frames[1234] = 0.100;

        var series = FrameStatistics.Compute(frames, 5).FrameTimeSeries;

        Assert.Equal(500, series.Points.Count);
        Assert.Equal(100, series.Points.Single(p => p.X == 1232).Y, 9);
        Assert.Equal(100, series.Points.Max(p => p.Y), 9);
    }

    [Theory]
    [InlineData("llvmpipe (LLVM 20.1.2, 256 bits)", false, GpuRendererClass.Software)]
    [InlineData("Google SwiftShader", false, GpuRendererClass.Software)]
    [InlineData("GDI Generic", false, GpuRendererClass.Software)]
    [InlineData("Android Emulator OpenGL ES Translator (Google SwiftShader)", false, GpuRendererClass.Software)]
    [InlineData("Android Emulator OpenGL ES Translator (NVIDIA GeForce RTX 3060)", false, GpuRendererClass.Virtual)]
    [InlineData("virgl (NVIDIA GeForce RTX 3060)", false, GpuRendererClass.Virtual)]
    [InlineData("SVGA3D; build: RELEASE;", false, GpuRendererClass.Virtual)]
    [InlineData("NVIDIA GeForce RTX 4090/PCIe/SSE2", false, GpuRendererClass.Hardware)]
    [InlineData("AMD Radeon RX 7900 XTX (radeonsi, navi31, LLVM 18.1.8, DRM 3.57)", false, GpuRendererClass.Hardware)]
    [InlineData("Some GPU", true, GpuRendererClass.Software)]
    public void Classify_RecognizesSoftwareAndVirtualRenderers(string renderer, bool platformSoftware, GpuRendererClass expected)
    {
        Assert.Equal(expected, GpuApiInfo.Classify(renderer, platformSoftware).Class);
    }

    [Theory]
    [InlineData("OpenGL", GpuApi.OpenGL)]
    [InlineData("gl", GpuApi.OpenGL)]
    [InlineData("OpenGL ES", GpuApi.OpenGLES)]
    [InlineData("gles", GpuApi.OpenGLES)]
    [InlineData("ES", GpuApi.OpenGLES)]
    [InlineData("auto", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void ApiNames_ParsesKnownNames(string? text, GpuApi? expected)
    {
        Assert.True(ApiNames.TryParse(text, out var api));
        Assert.Equal(expected, api);
    }

    [Fact]
    public void ApiNames_RejectsUnknownNames()
    {
        Assert.False(ApiNames.TryParse("vulkan", out _));
        Assert.Throws<ArgumentException>(() => GpuTestPlanSource.ParseApi("metal"));
    }

    [Fact]
    public void Availability_WithoutContext_ExplainsWhy()
    {
        var result = GpuAvailability.Check(new GpuProbeResult { Error = "no driver" }, new GpuTestOptions(), GpuFeature.Graphics, null);

        Assert.False(result.IsSupported);
        Assert.Contains("no driver", result.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Availability_SoftwareRenderer_RunsOnlyWhenAllowed()
    {
        var probe = Probe(GpuApi.OpenGL, 4, 5, GpuRendererClass.Software);

        var refused = GpuAvailability.Check(probe, new GpuTestOptions(), GpuFeature.Graphics, (1920, 1080));
        var allowed = GpuAvailability.Check(probe, new GpuTestOptions { AllowSoftwareRenderer = true }, GpuFeature.Graphics, (1920, 1080));

        Assert.False(refused.IsSupported);
        Assert.Contains("software", refused.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.True(allowed.IsSupported);
    }

    [Theory]
    [InlineData(GpuApi.OpenGL, 3, 2, "Graphics", false)]
    [InlineData(GpuApi.OpenGL, 3, 3, "Graphics", true)]
    [InlineData(GpuApi.OpenGL, 3, 3, "Tessellation", false)]
    [InlineData(GpuApi.OpenGL, 4, 1, "Tessellation", true)]
    [InlineData(GpuApi.OpenGL, 4, 1, "Compute", false)]
    [InlineData(GpuApi.OpenGL, 4, 3, "Compute", true)]
    [InlineData(GpuApi.OpenGLES, 3, 0, "Graphics", true)]
    [InlineData(GpuApi.OpenGLES, 3, 1, "Compute", true)]
    [InlineData(GpuApi.OpenGLES, 3, 1, "Tessellation", false)]
    [InlineData(GpuApi.OpenGLES, 3, 2, "Tessellation", true)]
    public void Availability_FollowsApiVersions(GpuApi api, int major, int minor, string feature, bool expected)
    {
        var result = GpuAvailability.Check(Probe(api, major, minor, GpuRendererClass.Hardware), new GpuTestOptions(), Enum.Parse<GpuFeature>(feature), null);

        Assert.Equal(expected, result.IsSupported);
    }

    [Fact]
    public void Availability_RefusesFramesLargerThanTheDriverLimit()
    {
        var result = GpuAvailability.Check(Probe(GpuApi.OpenGL, 4, 6, GpuRendererClass.Hardware, maxSize: 4096), new GpuTestOptions(), GpuFeature.Graphics, GpuResolution.Uhd8K.ToSize());

        Assert.False(result.IsSupported);
        Assert.Contains("4096", result.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Catalog_DefinitionsAreUniqueAndScoredByPrefix()
    {
        var definitions = GpuTestCatalog.Definitions;

        Assert.Equal(definitions.Count, definitions.Select(d => d.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.All(definitions, d =>
        {
            Assert.Equal(BenchmarkCategory.Gpu, d.Category);
            Assert.Equal(WorkloadClass.Portable, d.Class);
            Assert.True(d.Version >= 1);
            ScoreKind? expected = d.Id.StartsWith("gpu.compute.", StringComparison.Ordinal) ? ScoreKind.GpuCompute
                : d.Id.StartsWith("gpu.scene.", StringComparison.Ordinal) ? ScoreKind.Gpu
                : null;
            Assert.Equal(expected, d.ScoreKind);
        });
        Assert.Contains(definitions, d => d.Id == "gpu.transfer" && d.ScoreKind is null);
    }

    [Fact]
    public void Catalog_CreatesOneTestPerDefinition()
    {
        var tests = GpuTestCatalog.Create(EngineEnvironment.Detect(), new GpuTestOptions(), new GpuProbeResult { Error = "none" }, null);

        Assert.Equal(GpuTestCatalog.Definitions, tests.Select(t => t.Definition));
        Assert.All(tests, t => Assert.False(t.CheckAvailability(EngineEnvironment.Detect()).IsSupported));
    }

    private static GpuProbeResult Probe(GpuApi api, int major, int minor, GpuRendererClass rendererClass, int maxSize = 16384) => new()
    {
        Info = new GpuApiInfo
        {
            Api = api,
            Major = major,
            Minor = minor,
            Version = $"{major}.{minor}",
            ShadingLanguageVersion = "test",
            Vendor = "test",
            Renderer = rendererClass == GpuRendererClass.Software ? "llvmpipe" : "Test GPU",
            Platform = "test",
            RendererClass = rendererClass,
            RendererClassReason = "test",
            MaxTextureSize = maxSize,
            MaxRenderbufferSize = maxSize,
        },
    };
}
