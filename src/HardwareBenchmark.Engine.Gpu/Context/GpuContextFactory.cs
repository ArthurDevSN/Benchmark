namespace HardwareBenchmark.Engine.Gpu.Context;

/// <summary>Creates an offscreen context with the platform's native API: EGL (Linux, Android), WGL (Windows) or CGL (macOS).</summary>
internal static class GpuContextFactory
{
    /// <summary>
    /// Creates a context current on the calling thread. With an explicit <paramref name="preferred"/> API there is no
    /// fallback: asking for OpenGL ES and silently measuring OpenGL would mislabel the result.
    /// </summary>
    public static GpuContext Create(GpuApi? preferred, ICollection<string> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        var errors = new List<string>();
        foreach (var api in ApiOrder(preferred))
        {
            try
            {
                return CreateFor(api, diagnostics);
            }
            catch (GpuUnavailableException ex)
            {
                errors.Add(ex.Message);
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                errors.Add($"{ApiNames.Display(api)}: the graphics driver library could not be loaded ({ex.Message}).");
            }
        }

        throw new GpuUnavailableException(string.Join(" ", errors));
    }

    public static IReadOnlyList<GpuApi> ApiOrder(GpuApi? preferred) =>
        preferred is { } api ? [api]
        : OperatingSystem.IsAndroid() ? [GpuApi.OpenGLES]
        : [GpuApi.OpenGL, GpuApi.OpenGLES];

    private static GpuContext CreateFor(GpuApi api, ICollection<string> diagnostics)
    {
        if (OperatingSystem.IsIOS() || OperatingSystem.IsTvOS() || OperatingSystem.IsMacCatalyst())
        {
            throw new GpuUnavailableException("The GPU tests need a Metal backend on iOS, which is not implemented yet (OpenGL ES is deprecated there).");
        }

        if (OperatingSystem.IsWindows())
        {
            return api == GpuApi.OpenGL
                ? WglContext.Create(diagnostics)
                : throw new GpuUnavailableException("OpenGL ES is not provided by Windows drivers; use OpenGL.");
        }

        if (OperatingSystem.IsMacOS())
        {
            return api == GpuApi.OpenGL
                ? CglContext.Create(diagnostics)
                : throw new GpuUnavailableException("OpenGL ES is not available on macOS; use OpenGL.");
        }

        return EglContext.Create(api, diagnostics);
    }
}

/// <summary>Parsing and display names of <see cref="GpuApi"/> (the user option "PreferredApi").</summary>
public static class ApiNames
{
    public static string Display(GpuApi api) => api == GpuApi.OpenGL ? "OpenGL" : "OpenGL ES";

    /// <summary>Accepts "OpenGL"/"gl" and "OpenGL ES"/"gles"/"es" (case-insensitive). Null, empty or "auto" = automatic.</summary>
    public static bool TryParse(string? text, out GpuApi? api)
    {
        var value = text?.Trim().Replace(" ", string.Empty, StringComparison.Ordinal).ToLowerInvariant();
        switch (value)
        {
            case null or "" or "auto":
                api = null;
                return true;
            case "opengl" or "gl":
                api = GpuApi.OpenGL;
                return true;
            case "opengles" or "gles" or "es":
                api = GpuApi.OpenGLES;
                return true;
            default:
                api = null;
                return false;
        }
    }
}
