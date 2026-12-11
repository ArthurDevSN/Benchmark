using System.Globalization;
using System.Numerics;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Engine.Gpu.Rendering;
using Silk.NET.OpenGL;

namespace HardwareBenchmark.Engine.Gpu.Scenes;

/// <summary>
/// 2D: thousands of rotating, tinted, alpha-blended sprites sampled from a mipmapped texture atlas. Bound by texture
/// sampling, blending and fill rate (sprites overlap many times).
/// </summary>
internal sealed class SpriteScene : IGpuScene
{
    private const int AtlasSize = 512;
    private const float SpriteSize = 0.035f;

    private readonly int _count;
    private GL _gl = null!;
    private RenderTarget _target = null!;
    private ShaderProgram? _program;
    private EmptyVertexArray? _vertexArray;
    private uint _atlas;

    public SpriteScene(GpuQualityPreset preset)
    {
        _count = preset switch
        {
            GpuQualityPreset.Low => 5_000,
            GpuQualityPreset.Medium => 10_000,
            GpuQualityPreset.High => 20_000,
            GpuQualityPreset.Ultra => 40_000,
            _ => 80_000,
        };
        Info = new Dictionary<string, string>
        {
            ["sprites"] = _count.ToString(CultureInfo.InvariantCulture),
            ["atlas"] = $"{AtlasSize}x{AtlasSize} RGBA8, mipmapped, trilinear",
            ["blending"] = "alpha (SRC_ALPHA, ONE_MINUS_SRC_ALPHA)",
        };
    }

    public IReadOnlyDictionary<string, string> Info { get; }

    public double MinimumCoverage => 0.2;

    public unsafe void Initialize(GpuDevice device, RenderTarget target)
    {
        _gl = device.Gl;
        _target = target;
        _program = ShaderProgram.Create(device, ShaderLevel.Base, (ShaderType.VertexShader, "sprites.vert.glsl"), (ShaderType.FragmentShader, "sprites.frag.glsl"));
        _program.Use();
        _program.Set("uAtlas", 0);
        _vertexArray = new EmptyVertexArray(_gl);

        var pixels = CreateAtlas();
        _atlas = _gl.GenTexture();
        _gl.BindTexture(TextureTarget.Texture2D, _atlas);
        fixed (byte* data = pixels)
        {
            _gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba8, AtlasSize, AtlasSize, 0, PixelFormat.Rgba, PixelType.UnsignedByte, data);
        }

        _gl.GenerateMipmap(TextureTarget.Texture2D);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)GLEnum.LinearMipmapLinear);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)GLEnum.Linear);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)GLEnum.ClampToEdge);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)GLEnum.ClampToEdge);
    }

    public void Render(int frame)
    {
        _target.Bind();
        _gl.Disable(EnableCap.DepthTest);
        _gl.Disable(EnableCap.CullFace);
        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
        _gl.ClearColor(0.05f, 0.06f, 0.08f, 1f);
        _gl.Clear(ClearBufferMask.ColorBufferBit);
        _program!.Use();
        _program.Set("uTime", GpuMath.Time(frame));
        _program.Set("uSize", SpriteSize);
        _program.Set("uAspect", new Vector2(_target.Height / (float)_target.Width, 1f));
        _gl.ActiveTexture(TextureUnit.Texture0);
        _gl.BindTexture(TextureTarget.Texture2D, _atlas);
        _vertexArray!.Bind();
        _gl.DrawArraysInstanced(PrimitiveType.TriangleStrip, 0, 4, (uint)_count);
        _gl.Disable(EnableCap.Blend);
    }

    public void Dispose()
    {
        _program?.Dispose();
        _vertexArray?.Dispose();
        if (_atlas != 0)
        {
            _gl.DeleteTexture(_atlas);
        }
    }

    /// <summary>2×2 atlas of procedural sprites (disc, ring, star, striped tile) with transparent borders.</summary>
    private static byte[] CreateAtlas()
    {
        const int Cell = AtlasSize / 2;
        var pixels = new byte[AtlasSize * AtlasSize * 4];
        for (var cell = 0; cell < 4; cell++)
        {
            var cx = (cell & 1) * Cell;
            var cy = (cell >> 1) * Cell;
            for (var y = 0; y < Cell; y++)
            {
                for (var x = 0; x < Cell; x++)
                {
                    var u = ((x + 0.5f) / Cell * 2) - 1;
                    var v = ((y + 0.5f) / Cell * 2) - 1;
                    var d = MathF.Sqrt((u * u) + (v * v));
                    var (alpha, shade) = cell switch
                    {
                        0 => (SmoothStep(0.92f, 0.80f, d), 1f - (0.35f * d)),
                        1 => (SmoothStep(0.14f, 0.06f, MathF.Abs(d - 0.62f)), 0.95f),
                        2 => (SmoothStep(0.05f, -0.03f, d - (0.55f + (0.3f * MathF.Cos(5 * MathF.Atan2(v, u))))), 1f - (0.3f * d)),
                        _ => (SmoothStep(0.9f, 0.82f, MathF.Max(MathF.Abs(u), MathF.Abs(v))), ((int)MathF.Floor((u + v + 2) * 4) & 1) == 0 ? 1f : 0.65f),
                    };
                    var offset = (((cy + y) * AtlasSize) + cx + x) * 4;
                    var value = (byte)Math.Clamp(shade * 255f, 0, 255);
                    pixels[offset] = value;
                    pixels[offset + 1] = value;
                    pixels[offset + 2] = value;
                    pixels[offset + 3] = (byte)Math.Clamp(alpha * 255f, 0, 255);
                }
            }
        }

        return pixels;
    }

    private static float SmoothStep(float edge0, float edge1, float x)
    {
        var t = Math.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3 - (2 * t));
    }
}
