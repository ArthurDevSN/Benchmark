using System.Globalization;
using System.Numerics;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Engine.Gpu.Rendering;
using Silk.NET.OpenGL;

namespace HardwareBenchmark.Engine.Gpu.Scenes;

/// <summary>
/// Tessellation: a terrain of quad patches subdivided by the tessellator at a fixed level and displaced by fractal
/// noise evaluated per generated vertex (normals by central differences). Exercises the tessellation stages and
/// vertex throughput. Requires OpenGL 4.0 or OpenGL ES 3.2.
/// </summary>
internal sealed class TerrainScene : IGpuScene
{
    private const float Extent = 40f;
    private const float Height = 9f;

    /// <summary>
    /// Upper bound of tessellator-generated vertices per draw call: the patches are drawn in chunks of equal size.
    /// One huge tessellated draw is legal, but some drivers handle it badly (Mesa llvmpipe slows down quadratically
    /// with the draw size and corrupts geometry beyond about 64k generated vertices). The chunking is identical on
    /// every renderer, so the work stays the same.
    /// </summary>
    private const int MaxVerticesPerDraw = 16_384;

    private readonly int _patches;
    private readonly int _level;
    private readonly int _patchesPerDraw;
    private GL _gl = null!;
    private RenderTarget _target = null!;
    private ShaderProgram? _program;
    private EmptyVertexArray? _vertexArray;

    public TerrainScene(GpuQualityPreset preset)
    {
        (_patches, _level) = preset switch
        {
            GpuQualityPreset.Low => (16, 8),
            GpuQualityPreset.Medium => (24, 16),
            GpuQualityPreset.High => (32, 24),
            GpuQualityPreset.Ultra => (40, 32),
            _ => (48, 48),
        };
        var triangles = (long)_patches * _patches * _level * _level * 2;
        _patchesPerDraw = Math.Max(1, MaxVerticesPerDraw / ((_level + 1) * (_level + 1)));
        var draws = ((_patches * _patches) + _patchesPerDraw - 1) / _patchesPerDraw;
        Info = new Dictionary<string, string>
        {
            ["patches"] = $"{_patches}x{_patches}",
            ["tessellationLevel"] = _level.ToString(CultureInfo.InvariantCulture),
            ["triangles"] = triangles.ToString(CultureInfo.InvariantCulture),
            ["displacement"] = "5-octave value noise per vertex, normals by central differences",
            ["drawCalls"] = draws.ToString(CultureInfo.InvariantCulture),
        };
    }

    /// <summary>Tessellation level the preset needs (checked against GL_MAX_TESS_GEN_LEVEL).</summary>
    public int Level => _level;

    public IReadOnlyDictionary<string, string> Info { get; }

    public double MinimumCoverage => 0.4;

    public void Initialize(GpuDevice device, RenderTarget target)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (device.Info.MaxTessellationLevel < _level)
        {
            throw new GpuWorkloadException($"The driver supports tessellation level {device.Info.MaxTessellationLevel}; this preset needs {_level}.");
        }

        _gl = device.Gl;
        _target = target;
        _program = ShaderProgram.Create(
            device,
            ShaderLevel.Tessellation,
            (ShaderType.VertexShader, "terrain.vert.glsl"),
            (ShaderType.TessControlShader, "terrain.tesc.glsl"),
            (ShaderType.TessEvaluationShader, "terrain.tese.glsl"),
            (ShaderType.FragmentShader, "terrain.frag.glsl"));
        _vertexArray = new EmptyVertexArray(_gl);
    }

    public void Render(int frame)
    {
        var time = GpuMath.Time(frame);
        var angle = 0.3f + (time * 0.06f);
        var eye = new Vector3(MathF.Cos(angle) * Extent * 1.15f, Extent * 0.55f, MathF.Sin(angle) * Extent * 1.15f);
        var view = Matrix4x4.CreateLookAt(eye, Vector3.Zero, Vector3.UnitY);
        var projection = GpuMath.Perspective(MathF.PI / 3f, _target.Width / (float)_target.Height, 0.5f, Extent * 5f);

        _target.Bind();
        _gl.Enable(EnableCap.DepthTest);
        _gl.DepthFunc(DepthFunction.Less);
        _gl.Disable(EnableCap.CullFace);
        _gl.Disable(EnableCap.Blend);
        _gl.ClearColor(0.62f, 0.70f, 0.80f, 1f);
        _gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
        _program!.Use();
        _program.Set("uPatches", _patches);
        _program.Set("uExtent", Extent);
        _program.Set("uLevel", (float)_level);
        _program.Set("uViewProj", view * projection);
        _program.Set("uTime", time);
        _program.Set("uHeight", Height);
        _program.Set("uCameraPos", eye);
        _program.Set("uSunDirection", Vector3.Normalize(new Vector3(0.4f, 0.7f, 0.2f)));
        _gl.PatchParameter(PatchParameterName.Vertices, 4);
        _vertexArray!.Bind();
        var total = _patches * _patches;
        for (var first = 0; first < total; first += _patchesPerDraw)
        {
            var count = Math.Min(_patchesPerDraw, total - first);
            _gl.DrawArrays(PrimitiveType.Patches, first * 4, (uint)(count * 4));
        }
    }

    public void Dispose()
    {
        _program?.Dispose();
        _vertexArray?.Dispose();
    }
}
