using Silk.NET.OpenGL;

namespace HardwareBenchmark.Engine.Gpu.Context;

/// <summary>Graphics API family used by the offscreen renderer.</summary>
public enum GpuApi
{
    OpenGL,
    OpenGLES,
}

/// <summary>
/// An OpenGL or OpenGL ES context that is current on the thread that created it. The benchmark never presents to a
/// window: every frame is rendered into an application-owned framebuffer object, so there is no swap interval (VSync)
/// and no compositor in the measurement.
/// </summary>
internal abstract class GpuContext : IDisposable
{
    private bool _disposed;

    protected GpuContext(GpuApi api, string platform)
    {
        Api = api;
        Platform = platform;
    }

    public GpuApi Api { get; }

    /// <summary>Context creation path, for example "EGL device (/dev/dri/renderD128)", "WGL" or "CGL".</summary>
    public string Platform { get; }

    /// <summary>
    /// The platform itself reported a software device (EGL_MESA_device_software, a generic WGL pixel format...).
    /// The renderer string is checked as well (see <see cref="GpuCapabilities"/>).
    /// </summary>
    public bool PlatformReportsSoftware { get; init; }

    /// <summary>Device node or name reported by the platform, when it reports one.</summary>
    public string? DeviceName { get; init; }

    public GL Gl { get; protected init; } = null!;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Release();
        GC.SuppressFinalize(this);
    }

    /// <summary>Makes the context non-current and destroys it. Called on the thread that created the context.</summary>
    protected abstract void Release();
}

/// <summary>No usable OpenGL / OpenGL ES context could be created (missing driver, unsupported platform...).</summary>
public sealed class GpuUnavailableException : Exception
{
    public GpuUnavailableException(string message)
        : base(message)
    {
    }

    public GpuUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public GpuUnavailableException()
    {
    }
}
