namespace HardwareBenchmark.Engine.Abstractions;

/// <summary>Who renders the frames of the GPU tests.</summary>
public enum GraphicsRendererClass
{
    /// <summary>A GPU driver.</summary>
    Hardware,

    /// <summary>The CPU (llvmpipe, SwiftShader, WARP...): the GPU is not measured.</summary>
    Software,

    /// <summary>A paravirtualized device that forwards the work to a host GPU.</summary>
    Virtual,
}

/// <summary>
/// Graphics context used by the GPU tests, as the driver reports it. Values the driver does not report stay null;
/// when no context can be created, <see cref="Error"/> says why.
/// </summary>
public sealed record GraphicsContextSummary
{
    public string? Error { get; init; }

    /// <summary>API and version, e.g. "OpenGL 4.5" or "OpenGL ES 3.2".</summary>
    public string? Api { get; init; }

    /// <summary>Version string of the driver.</summary>
    public string? DriverVersion { get; init; }

    public string? ShadingLanguage { get; init; }
    public string? Vendor { get; init; }
    public string? Renderer { get; init; }
    public GraphicsRendererClass? RendererClass { get; init; }

    /// <summary>Why the renderer was classified as it was.</summary>
    public string? RendererClassReason { get; init; }

    /// <summary>Context platform and device, e.g. "EGL, EGL software device".</summary>
    public string? Context { get; init; }

    public bool SupportsTessellation { get; init; }
    public bool SupportsCompute { get; init; }

    /// <summary>Largest offscreen render target in pixels (width and height).</summary>
    public int? LargestRenderTarget { get; init; }

    /// <summary>Video memory reported by the driver; null when not reported (and always for software renderers).</summary>
    public long? VideoMemoryBytes { get; init; }

    /// <summary>Attempts that failed before the context was created (or before giving up).</summary>
    public IReadOnlyList<string> Diagnostics { get; init; } = [];

    public bool IsAvailable => Api is not null;
}

/// <summary>Describes the graphics context of the GPU tests. Registered by the GPU engine; builds without it do not have one.</summary>
public interface IGraphicsInfoProvider
{
    /// <summary>
    /// Opens a context with the preferred API ("OpenGL", "OpenGL ES"; null = the best one available) and describes it.
    /// The first call per API can take a few seconds; the result is cached.
    /// </summary>
    GraphicsContextSummary Describe(string? preferredApi = null);
}
