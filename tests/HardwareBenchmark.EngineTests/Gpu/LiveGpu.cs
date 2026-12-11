using HardwareBenchmark.Engine.Gpu;
using HardwareBenchmark.Engine.Gpu.Context;
using HardwareBenchmark.Engine.Gpu.Rendering;

namespace HardwareBenchmark.EngineTests.Gpu;

/// <summary>
/// Runs a test body with a real OpenGL / OpenGL ES context on a dedicated thread (contexts belong to one thread).
/// Tests are skipped, not failed, on machines without any driver; on CI the Mesa software renderer provides one.
/// </summary>
internal static class LiveGpu
{
    public static readonly TimeSpan Timeout = TimeSpan.FromMinutes(3);

    public static GpuProbeResult RequireContext(GpuApi? api = null)
    {
        var probe = GpuProbe.Probe(api);
        Assert.SkipWhen(probe.Info is null, $"No OpenGL / OpenGL ES context: {probe.Error}");
        return probe;
    }

    public static T Run<T>(Func<GpuDevice, T> body, GpuApi? api = null)
    {
        RequireContext(api);
        return GpuThread.Run("hb-gpu-test", () =>
        {
            using var context = GpuContextFactory.Create(api, new List<string>());
            var device = new GpuDevice(context.Gl, GpuApiInfo.Query(context));
            return body(device);
        }, Timeout);
    }
}

/// <summary>GPU tests share the driver and use every core with software renderers: run them one at a time.</summary>
[CollectionDefinition("gpu", DisableParallelization = true)]
public sealed class GpuCollection;
