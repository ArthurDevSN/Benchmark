using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Engine.Abstractions;
using HardwareBenchmark.Engine.Gpu.Context;

namespace HardwareBenchmark.Engine.Gpu.Tests;

/// <summary>API features a GPU workload needs beyond the OpenGL 3.3 / OpenGL ES 3.0 baseline.</summary>
internal enum GpuFeature
{
    Graphics,
    Tessellation,
    Compute,
}

/// <summary>Decides from what the driver reported whether a GPU workload can run, and explains why not.</summary>
internal static class GpuAvailability
{
    public static TestAvailability Check(GpuProbeResult probe, GpuTestOptions options, GpuFeature feature, (int Width, int Height)? frame)
    {
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentNullException.ThrowIfNull(options);
        if (probe.Info is not { } info)
        {
            return TestAvailability.Unsupported($"No OpenGL or OpenGL ES driver could create a context: {probe.Error}");
        }

        if (!info.MeetsBaseline)
        {
            return TestAvailability.Unsupported($"The driver provides {info.VersionLabel}; OpenGL 3.3 or OpenGL ES 3.0 is required.");
        }

        if (info.IsSoftware && !options.AllowSoftwareRenderer)
        {
            return TestAvailability.Unsupported(
                $"Only a software renderer is available ({info.Renderer}): it runs on the CPU, so GPU workloads run only when software rendering is explicitly allowed (results are then labelled and not scored).");
        }

        switch (feature)
        {
            case GpuFeature.Tessellation when !info.SupportsTessellation:
                return TestAvailability.Unsupported($"Tessellation shaders need OpenGL 4.0 or OpenGL ES 3.2; the driver provides {info.VersionLabel}.");
            case GpuFeature.Compute when !info.SupportsCompute:
                return TestAvailability.Unsupported(OperatingSystem.IsMacOS()
                    ? "Compute shaders need OpenGL 4.3, but macOS stops at OpenGL 4.1 (a Metal backend is planned)."
                    : $"Compute shaders need OpenGL 4.3 or OpenGL ES 3.1; the driver provides {info.VersionLabel}.");
        }

        if (frame is { } size)
        {
            var max = Math.Min(info.MaxTextureSize, info.MaxRenderbufferSize);
            if (size.Width > max || size.Height > max)
            {
                return TestAvailability.Unsupported($"{size.Width}×{size.Height} exceeds the largest render target of this driver ({max} pixels).");
            }
        }

        return TestAvailability.Supported;
    }
}
