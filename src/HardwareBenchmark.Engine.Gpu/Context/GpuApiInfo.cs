using System.Globalization;
using Silk.NET.OpenGL;

namespace HardwareBenchmark.Engine.Gpu.Context;

/// <summary>How the frames are produced. Software and virtual renderers are never compared with hardware results.</summary>
public enum GpuRendererClass
{
    /// <summary>A GPU driver renders the frames.</summary>
    Hardware,

    /// <summary>The CPU rasterizes the frames (llvmpipe, SwiftShader, WARP, GDI Generic...): the GPU is not measured.</summary>
    Software,

    /// <summary>A paravirtualized device forwards the work to a host GPU (virgl, VMware SVGA...).</summary>
    Virtual,
}

/// <summary>What the OpenGL / OpenGL ES driver reports about itself, read from a live context (never assumed).</summary>
public sealed record GpuApiInfo
{
    public required GpuApi Api { get; init; }
    public required int Major { get; init; }
    public required int Minor { get; init; }
    public required string Version { get; init; }
    public required string ShadingLanguageVersion { get; init; }
    public required string Vendor { get; init; }
    public required string Renderer { get; init; }

    /// <summary>Context creation path (EGL device, EGL surfaceless, WGL, CGL...).</summary>
    public required string Platform { get; init; }

    public string? DeviceName { get; init; }
    public required GpuRendererClass RendererClass { get; init; }

    /// <summary>Why <see cref="RendererClass"/> was chosen (the matching evidence).</summary>
    public required string RendererClassReason { get; init; }

    public int MaxTextureSize { get; init; }
    public int MaxRenderbufferSize { get; init; }
    public int MaxSamples { get; init; }
    public int MaxTessellationLevel { get; init; }
    public int MaxComputeWorkGroupInvocations { get; init; }
    public long MaxShaderStorageBlockSize { get; init; }
    public int ShaderStorageOffsetAlignment { get; init; }

    /// <summary>Dedicated video memory reported by GL_NVX_gpu_memory_info. Null when the driver does not report it, and for software renderers (no video memory).</summary>
    public long? DedicatedMemoryBytes { get; init; }

    public IReadOnlySet<string> Extensions { get; init; } = new HashSet<string>();

    public string ApiName => Api == GpuApi.OpenGL ? "OpenGL" : "OpenGL ES";

    public string VersionLabel => string.Create(CultureInfo.InvariantCulture, $"{ApiName} {Major}.{Minor}");

    /// <summary>OpenGL 3.3 core or OpenGL ES 3.0: the baseline of every scene.</summary>
    public bool MeetsBaseline => Api == GpuApi.OpenGL ? AtLeast(3, 3) : AtLeast(3, 0);

    /// <summary>Compute shaders and shader storage buffers (OpenGL 4.3, OpenGL ES 3.1).</summary>
    public bool SupportsCompute => Api == GpuApi.OpenGL ? AtLeast(4, 3) : AtLeast(3, 1);

    /// <summary>Tessellation shaders (OpenGL 4.0, OpenGL ES 3.2).</summary>
    public bool SupportsTessellation => Api == GpuApi.OpenGL ? AtLeast(4, 0) : AtLeast(3, 2);

    public bool IsSoftware => RendererClass == GpuRendererClass.Software;

    public bool AtLeast(int major, int minor) => Major > major || (Major == major && Minor >= minor);

    /// <summary>Reads the driver strings and limits of the context current on this thread.</summary>
    internal static GpuApiInfo Query(GpuContext context)
    {
        var gl = context.Gl;
        var version = gl.GetStringS(StringName.Version) ?? string.Empty;
        var (major, minor) = ParseVersion(gl, version);
        var vendor = gl.GetStringS(StringName.Vendor) ?? string.Empty;
        var renderer = gl.GetStringS(StringName.Renderer) ?? string.Empty;
        var extensions = new HashSet<string>(StringComparer.Ordinal);
        var count = gl.GetInteger(GLEnum.NumExtensions);
        for (var i = 0; i < count; i++)
        {
            if (gl.GetStringS(GLEnum.Extensions, (uint)i) is { Length: > 0 } name)
            {
                extensions.Add(name);
            }
        }

        var (rendererClass, reason) = Classify(renderer, context.PlatformReportsSoftware);
        var info = new GpuApiInfo
        {
            Api = context.Api,
            Major = major,
            Minor = minor,
            Version = version,
            ShadingLanguageVersion = gl.GetStringS(StringName.ShadingLanguageVersion) ?? string.Empty,
            Vendor = vendor,
            Renderer = renderer,
            Platform = context.Platform,
            DeviceName = context.DeviceName,
            RendererClass = rendererClass,
            RendererClassReason = reason,
            Extensions = extensions,
            MaxTextureSize = gl.GetInteger(GLEnum.MaxTextureSize),
            MaxRenderbufferSize = gl.GetInteger(GLEnum.MaxRenderbufferSize),
            MaxSamples = gl.GetInteger(GLEnum.MaxSamples),
        };

        if (info.SupportsTessellation)
        {
            info = info with { MaxTessellationLevel = gl.GetInteger(GLEnum.MaxTessGenLevel) };
        }

        if (info.SupportsCompute)
        {
            gl.GetInteger64(GLEnum.MaxShaderStorageBlockSize, out long blockSize);
            info = info with
            {
                MaxComputeWorkGroupInvocations = gl.GetInteger(GLEnum.MaxComputeWorkGroupInvocations),
                MaxShaderStorageBlockSize = blockSize,
                ShaderStorageOffsetAlignment = gl.GetInteger(GLEnum.ShaderStorageBufferOffsetAlignment),
            };
        }

        // Software renderers advertise the extension too (Mesa), but what they report is not video memory.
        if (rendererClass != GpuRendererClass.Software && extensions.Contains("GL_NVX_gpu_memory_info"))
        {
            // GL_GPU_MEMORY_INFO_DEDICATED_VIDMEM_NVX, in KiB.
            var kib = gl.GetInteger((GLEnum)0x9047);
            info = info with { DedicatedMemoryBytes = kib > 0 ? kib * 1024L : null };
        }

        // Leave no error behind for the tests (some drivers raise one for queries they do not know).
        while (gl.GetError() != GLEnum.NoError)
        {
        }

        return info;
    }

    /// <summary>
    /// Classifies a renderer from the driver string. Software rasterizers are recognized by name; virtual devices by
    /// the paravirtual driver names. Everything else is a hardware driver.
    /// </summary>
    public static (GpuRendererClass Class, string Reason) Classify(string? renderer, bool platformReportsSoftware)
    {
        if (platformReportsSoftware)
        {
            return (GpuRendererClass.Software, "the platform reports a software device");
        }

        var text = renderer ?? string.Empty;
        foreach (var marker in SoftwareMarkers)
        {
            if (text.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                return (GpuRendererClass.Software, $"software rasterizer \"{marker}\"");
            }
        }

        foreach (var marker in VirtualMarkers)
        {
            if (text.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                return (GpuRendererClass.Virtual, $"paravirtualized device \"{marker}\"");
            }
        }

        return (GpuRendererClass.Hardware, "hardware driver");
    }

    private static readonly string[] SoftwareMarkers =
    [
        "llvmpipe", "softpipe", "swrast", "software rasterizer", "lavapipe", "swiftshader",
        "Microsoft Basic Render", "GDI Generic", "Apple Software Renderer", "OSMesa",
    ];

    // "Android Emulator OpenGL ES Translator (<host GPU>)" forwards to the host GPU (with SwiftShader it is software,
    // which the software markers catch first).
    private static readonly string[] VirtualMarkers = ["virgl", "virtio", "SVGA3D", "VMware", "VirtualBox", "Parallels", "Android Emulator"];

    private static (int Major, int Minor) ParseVersion(GL gl, string version)
    {
        var major = gl.GetInteger(GLEnum.MajorVersion);
        var minor = gl.GetInteger(GLEnum.MinorVersion);
        if (gl.GetError() == GLEnum.NoError && major > 0)
        {
            return (major, minor);
        }

        // Contexts older than 3.0 do not know GL_MAJOR_VERSION: parse "OpenGL ES 2.0 ..." / "2.1 Mesa ...".
        var text = version.StartsWith("OpenGL ES ", StringComparison.Ordinal) ? version["OpenGL ES ".Length..] : version;
        var parts = text.Split(['.', ' '], 3);
        return parts.Length >= 2
               && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out major)
               && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out minor)
            ? (major, minor)
            : (0, 0);
    }
}
