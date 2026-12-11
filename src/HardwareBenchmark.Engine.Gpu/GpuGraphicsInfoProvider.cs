using HardwareBenchmark.Engine.Abstractions;
using HardwareBenchmark.Engine.Gpu.Context;

namespace HardwareBenchmark.Engine.Gpu;

/// <summary>Describes the offscreen context of the GPU tests from the cached <see cref="GpuProbe"/> result.</summary>
internal sealed class GpuGraphicsInfoProvider : IGraphicsInfoProvider
{
    public GraphicsContextSummary Describe(string? preferredApi = null)
    {
        if (!ApiNames.TryParse(preferredApi, out var api))
        {
            return new GraphicsContextSummary { Error = $"Unknown graphics API \"{preferredApi}\": use OpenGL or OpenGL ES." };
        }

        var probe = GpuProbe.Probe(api);
        if (probe.Info is not { } info)
        {
            return new GraphicsContextSummary { Error = probe.Error ?? "No graphics context could be created.", Diagnostics = probe.Diagnostics };
        }

        return new GraphicsContextSummary
        {
            Api = info.VersionLabel,
            DriverVersion = info.Version,
            ShadingLanguage = info.ShadingLanguageVersion,
            Vendor = info.Vendor,
            Renderer = info.Renderer,
            RendererClass = info.RendererClass switch
            {
                GpuRendererClass.Software => GraphicsRendererClass.Software,
                GpuRendererClass.Virtual => GraphicsRendererClass.Virtual,
                _ => GraphicsRendererClass.Hardware,
            },
            RendererClassReason = info.RendererClassReason,
            Context = info.DeviceName is { } device ? $"{info.Platform}, {device}" : info.Platform,
            SupportsTessellation = info.SupportsTessellation,
            SupportsCompute = info.SupportsCompute,
            LargestRenderTarget = Math.Min(info.MaxTextureSize, info.MaxRenderbufferSize) is > 0 and var size ? size : null,
            VideoMemoryBytes = info.DedicatedMemoryBytes,
            Diagnostics = probe.Diagnostics,
        };
    }
}
