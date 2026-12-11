using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Engine.Abstractions;
using HardwareBenchmark.Engine.Gpu.Context;
using HardwareBenchmark.Engine.Gpu.Tests;

namespace HardwareBenchmark.Engine.Gpu;

/// <summary>
/// GPU plan: probes the driver once (cached) to decide availability; every test then opens its own context. The plan
/// warns when only a software or a virtual renderer is available.
/// </summary>
public sealed class GpuTestPlanSource : ITestPlanSource
{
    public BenchmarkCategory Category => BenchmarkCategory.Gpu;

    public TestPlan CreatePlan(ExecutionProfile profile, EngineEnvironment environment, TestPlanOptions options)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(options);
        var api = ParseApi(options.Gpu.PreferredApi);
        var probe = GpuProbe.Probe(api);
        var warnings = new List<string>();
        if (probe.Info is { } info)
        {
            options.Log?.Invoke($"GPU: {info.VersionLabel}, renderer \"{info.Renderer}\" ({info.RendererClass}), context {info.Platform}");
            if (info.IsSoftware)
            {
                warnings.Add(options.Gpu.AllowSoftwareRenderer
                    ? $"The GPU tests use a software renderer ({info.Renderer}): they measure the CPU, are labelled as software rendered and are not scored."
                    : $"Only a software renderer is available ({info.Renderer}): the GPU tests are not run unless software rendering is explicitly allowed.");
            }
            else if (info.RendererClass == GpuRendererClass.Virtual)
            {
                warnings.Add($"The GPU is virtual ({info.Renderer}): results include the virtualization overhead.");
            }
        }
        else
        {
            options.Log?.Invoke($"GPU: no context could be created ({probe.Error})");
        }

        return new TestPlan(Category, GpuTestCatalog.Create(environment, options.Gpu, probe, api), warnings: warnings);
    }

    internal static GpuApi? ParseApi(string? name) =>
        ApiNames.TryParse(name, out var api)
            ? api
            : throw new ArgumentException($"Unknown graphics API \"{name}\": use OpenGL or OpenGL ES (or leave it empty for automatic selection).", nameof(name));
}
