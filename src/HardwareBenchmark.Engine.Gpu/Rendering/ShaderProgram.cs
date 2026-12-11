using System.Collections.Concurrent;
using System.Numerics;
using System.Text;
using HardwareBenchmark.Engine.Gpu.Context;
using Silk.NET.OpenGL;

namespace HardwareBenchmark.Engine.Gpu.Rendering;

/// <summary>GLSL feature level of a program: selects the #version line for OpenGL and OpenGL ES.</summary>
internal enum ShaderLevel
{
    /// <summary>GLSL 3.30 core / GLSL ES 3.00.</summary>
    Base,

    /// <summary>GLSL 4.00 core / GLSL ES 3.20.</summary>
    Tessellation,

    /// <summary>GLSL 4.30 core / GLSL ES 3.10.</summary>
    Compute,
}

/// <summary>
/// Shader sources are embedded resources (Shaders/*.glsl) written once for both APIs: the loader prepends the
/// #version line, the GLSL ES precision statements and the shared functions of common.glsl.
/// </summary>
internal static class ShaderSources
{
    private static readonly ConcurrentDictionary<string, string> Cache = new(StringComparer.Ordinal);

    public static string Get(string fileName) => Cache.GetOrAdd(fileName, Load);

    public static string Header(GpuApi api, ShaderLevel level)
    {
        if (api == GpuApi.OpenGL)
        {
            return level switch
            {
                ShaderLevel.Tessellation => "#version 400 core\n#define HB_GLES 0\n",
                ShaderLevel.Compute => "#version 430 core\n#define HB_GLES 0\n",
                _ => "#version 330 core\n#define HB_GLES 0\n",
            };
        }

        var version = level switch
        {
            ShaderLevel.Tessellation => "#version 320 es\n",
            ShaderLevel.Compute => "#version 310 es\n",
            _ => "#version 300 es\n",
        };
        return version + "#define HB_GLES 1\nprecision highp float;\nprecision highp int;\nprecision highp sampler2D;\nprecision highp sampler2DShadow;\n";
    }

    private static string Load(string fileName)
    {
        var name = "Shaders." + fileName;
        using var stream = typeof(ShaderSources).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Embedded shader '{name}' is missing.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}

/// <summary>A linked GLSL program with cached uniform locations.</summary>
internal sealed class ShaderProgram : IDisposable
{
    private readonly GL _gl;
    private readonly Dictionary<string, int> _locations = new(StringComparer.Ordinal);

    private ShaderProgram(GL gl, uint handle)
    {
        _gl = gl;
        Handle = handle;
    }

    public uint Handle { get; }

    /// <summary>Compiles and links the stages. Each stage is "file.glsl" (or "shared.glsl+file.glsl"); common.glsl is included in every stage.</summary>
    public static ShaderProgram Create(GpuDevice device, ShaderLevel level, params (ShaderType Type, string File)[] stages)
    {
        ArgumentNullException.ThrowIfNull(device);
        var gl = device.Gl;
        var header = ShaderSources.Header(device.Info.Api, level) + ShaderSources.Get("common.glsl") + "\n#line 1\n";
        var program = gl.CreateProgram();
        var shaders = new List<uint>();
        try
        {
            foreach (var (type, file) in stages)
            {
                var shader = gl.CreateShader(type);
                shaders.Add(shader);
                // "a.glsl+b.glsl" concatenates shared code (lighting.glsl...) in front of a stage.
                var source = string.Concat(file.Split('+').Select(part => ShaderSources.Get(part) + "\n"));
                gl.ShaderSource(shader, header + source);
                gl.CompileShader(shader);
                if (gl.GetShader(shader, ShaderParameterName.CompileStatus) == 0)
                {
                    throw new GpuWorkloadException($"Shader {file} does not compile on this driver: {FirstLines(gl.GetShaderInfoLog(shader))}");
                }

                gl.AttachShader(program, shader);
            }

            gl.LinkProgram(program);
            if (gl.GetProgram(program, ProgramPropertyARB.LinkStatus) == 0)
            {
                throw new GpuWorkloadException($"Program {string.Join("+", stages.Select(s => s.File))} does not link: {FirstLines(gl.GetProgramInfoLog(program))}");
            }

            return new ShaderProgram(gl, program);
        }
        catch
        {
            gl.DeleteProgram(program);
            throw;
        }
        finally
        {
            foreach (var shader in shaders)
            {
                gl.DeleteShader(shader);
            }
        }
    }

    public void Use() => _gl.UseProgram(Handle);

    public int Location(string name)
    {
        if (!_locations.TryGetValue(name, out var location))
        {
            location = _gl.GetUniformLocation(Handle, name);
            _locations[name] = location;
        }

        return location;
    }

    public void Set(string name, int value) => _gl.Uniform1(Location(name), value);

    public void Set(string name, uint value) => _gl.Uniform1(Location(name), value);

    public void Set(string name, float value) => _gl.Uniform1(Location(name), value);

    public void Set(string name, Vector2 value) => _gl.Uniform2(Location(name), value.X, value.Y);

    public void Set(string name, Vector3 value) => _gl.Uniform3(Location(name), value.X, value.Y, value.Z);

    public void Set(string name, Vector4 value) => _gl.Uniform4(Location(name), value.X, value.Y, value.Z, value.W);

    public unsafe void Set(string name, Matrix4x4 value) => _gl.UniformMatrix4(Location(name), 1, false, (float*)&value);

    /// <summary>Uploads a vec4 array (only the first <paramref name="values"/>.Length elements).</summary>
    public unsafe void Set(string name, ReadOnlySpan<Vector4> values)
    {
        if (values.IsEmpty)
        {
            return;
        }

        fixed (Vector4* data = values)
        {
            _gl.Uniform4(Location(name), (uint)values.Length, (float*)data);
        }
    }

    public void Dispose() => _gl.DeleteProgram(Handle);

    private static string FirstLines(string log)
    {
        var lines = log.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return lines.Length == 0 ? "(no log)" : string.Join(" | ", lines.Take(4));
    }
}

/// <summary>A graphics workload cannot run as defined (shader rejected, resource allocation failed...).</summary>
public sealed class GpuWorkloadException : Exception
{
    public GpuWorkloadException(string message)
        : base(message)
    {
    }

    public GpuWorkloadException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public GpuWorkloadException()
    {
    }
}
