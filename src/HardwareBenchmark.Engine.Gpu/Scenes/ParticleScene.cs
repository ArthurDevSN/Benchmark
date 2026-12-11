using System.Globalization;
using System.Numerics;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Engine.Gpu.Rendering;
using Silk.NET.OpenGL;

namespace HardwareBenchmark.Engine.Gpu.Scenes;

/// <summary>
/// Particles: hundreds of thousands of camera-facing quads from 16 fountains, animated analytically in the vertex
/// shader and composited with additive blending. Bound by vertex throughput, overdraw and blending.
/// </summary>
internal sealed class ParticleScene : IGpuScene
{
    private const int Emitters = 16;

    private readonly int _count;
    private GL _gl = null!;
    private RenderTarget _target = null!;
    private ShaderProgram? _program;
    private EmptyVertexArray? _vertexArray;

    public ParticleScene(GpuQualityPreset preset)
    {
        _count = preset switch
        {
            GpuQualityPreset.Low => 50_000,
            GpuQualityPreset.Medium => 100_000,
            GpuQualityPreset.High => 200_000,
            GpuQualityPreset.Ultra => 400_000,
            _ => 800_000,
        };
        Info = new Dictionary<string, string>
        {
            ["particles"] = _count.ToString(CultureInfo.InvariantCulture),
            ["emitters"] = Emitters.ToString(CultureInfo.InvariantCulture),
            ["blending"] = "additive (ONE, ONE), no depth test",
        };
    }

    public IReadOnlyDictionary<string, string> Info { get; }

    public double MinimumCoverage => 0.05;

    public void Initialize(GpuDevice device, RenderTarget target)
    {
        _gl = device.Gl;
        _target = target;
        _program = ShaderProgram.Create(device, ShaderLevel.Base, (ShaderType.VertexShader, "particles.vert.glsl"), (ShaderType.FragmentShader, "particles.frag.glsl"));
        _vertexArray = new EmptyVertexArray(_gl);
    }

    public void Render(int frame)
    {
        var time = GpuMath.Time(frame);
        var angle = time * 0.12f;
        var eye = new Vector3(MathF.Cos(angle) * 20f, 7f, MathF.Sin(angle) * 20f);
        var view = Matrix4x4.CreateLookAt(eye, new Vector3(0, 4f, 0), Vector3.UnitY);
        var projection = GpuMath.Perspective(MathF.PI / 3f, _target.Width / (float)_target.Height, 0.1f, 100f);

        _target.Bind();
        _gl.Disable(EnableCap.DepthTest);
        _gl.Disable(EnableCap.CullFace);
        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.One, BlendingFactor.One);
        _gl.ClearColor(0.02f, 0.02f, 0.04f, 1f);
        _gl.Clear(ClearBufferMask.ColorBufferBit);
        _program!.Use();
        _program.Set("uViewProj", view * projection);

        // Camera axes in world space: the first two columns of the view matrix.
        _program.Set("uCameraRight", new Vector3(view.M11, view.M21, view.M31));
        _program.Set("uCameraUp", new Vector3(view.M12, view.M22, view.M32));
        _program.Set("uTime", time);
        _program.Set("uEmitters", Emitters);
        _vertexArray!.Bind();
        _gl.DrawArraysInstanced(PrimitiveType.TriangleStrip, 0, 4, (uint)_count);
        _gl.Disable(EnableCap.Blend);
    }

    public void Dispose()
    {
        _program?.Dispose();
        _vertexArray?.Dispose();
    }
}
