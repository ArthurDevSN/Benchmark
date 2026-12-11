using System.Globalization;
using System.Numerics;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Engine.Gpu.Rendering;
using Silk.NET.OpenGL;

namespace HardwareBenchmark.Engine.Gpu.Scenes;

[Flags]
internal enum ObjectFieldFeatures
{
    Lighting = 0,
    Shadows = 1,
    Reflections = 2,
}

/// <summary>
/// 3D: a grid of instanced spheres and tori on a floor, lit by a sun and many coloured point lights (Blinn-Phong,
/// per-pixel). Optional passes: a directional shadow map filtered with percentage-closer filtering, and planar
/// reflections (the field is rendered mirrored into a texture that the floor samples with ripples and a Fresnel term).
/// </summary>
internal sealed class ObjectFieldScene : IGpuScene
{
    private const float Spacing = 2f;
    private const int MaxLights = 32;

    private readonly ObjectFieldFeatures _features;
    private readonly Settings _settings;
    private readonly Vector4[] _lightPositions;
    private readonly Vector4[] _lightColors;
    private readonly Dictionary<string, string> _info;
    private GL _gl = null!;
    private RenderTarget _target = null!;
    private ShaderProgram? _objects;
    private ShaderProgram? _floor;
    private ShaderProgram? _depth;
    private Mesh? _sphere;
    private Mesh? _torus;
    private Mesh? _plane;
    private RenderTarget? _reflection;
    private uint _shadowFramebuffer;
    private uint _shadowMap;

    public ObjectFieldScene(GpuQualityPreset preset, ObjectFieldFeatures features)
    {
        _features = features;
        _settings = Settings.For(preset);
        _lightPositions = new Vector4[_settings.Lights];
        _lightColors = new Vector4[_settings.Lights];
        _info = new Dictionary<string, string>
        {
            ["objects"] = (_settings.Grid * _settings.Grid).ToString(CultureInfo.InvariantCulture),
            ["pointLights"] = _settings.Lights.ToString(CultureInfo.InvariantCulture),
            ["sphere"] = $"{_settings.SphereSlices}x{_settings.SphereStacks} segments",
            ["torus"] = $"{_settings.TorusSegments}x{_settings.TorusSides} segments",
            ["shading"] = "per-pixel Blinn-Phong, sun + point lights, exponential fog",
        };
        if (features.HasFlag(ObjectFieldFeatures.Shadows))
        {
            _info["shadowMap"] = $"{_settings.ShadowMapSize}x{_settings.ShadowMapSize} depth, PCF {(2 * _settings.PcfRadius) + 1}x{(2 * _settings.PcfRadius) + 1} (hardware 2x2 compare per tap)";
        }

        if (features.HasFlag(ObjectFieldFeatures.Reflections))
        {
            _info["reflection"] = string.Create(CultureInfo.InvariantCulture, $"planar, {_settings.ReflectionScale:P0} of the frame resolution, {_settings.ReflectionTaps} taps");
        }

    }

    public IReadOnlyDictionary<string, string> Info => _info;

    public double MinimumCoverage => 0.5;

    /// <summary>Triangles drawn per frame by the main pass (for the record).</summary>
    public long TrianglesPerFrame { get; private set; }

    public unsafe void Initialize(GpuDevice device, RenderTarget target)
    {
        _gl = device.Gl;
        _target = target;
        _objects = ShaderProgram.Create(device, ShaderLevel.Base, (ShaderType.VertexShader, "objects.vert.glsl"), (ShaderType.FragmentShader, "lighting.glsl+objects.frag.glsl"));
        _floor = ShaderProgram.Create(device, ShaderLevel.Base, (ShaderType.VertexShader, "floor.vert.glsl"), (ShaderType.FragmentShader, "lighting.glsl+floor.frag.glsl"));
        foreach (var program in new[] { _objects, _floor })
        {
            // Distinct texture units: a sampler2D and a sampler2DShadow may never share one.
            program.Use();
            program.Set("uShadowMap", 1);
            program.Set("uReflection", 2);
        }

        _sphere = Mesh.Sphere(_gl, _settings.SphereSlices, _settings.SphereStacks);
        _torus = Mesh.Torus(_gl, 1f, 0.38f, _settings.TorusSegments, _settings.TorusSides);
        _plane = Mesh.Plane(_gl, HalfExtent * 1.8f);
        var objects = _settings.Grid * _settings.Grid;
        TrianglesPerFrame = ((objects + 1) / 2 * (long)_sphere.TriangleCount) + (objects / 2 * (long)_torus.TriangleCount) + 2;
        _info["trianglesPerPass"] = TrianglesPerFrame.ToString(CultureInfo.InvariantCulture);

        if (_features.HasFlag(ObjectFieldFeatures.Shadows))
        {
            _depth = ShaderProgram.Create(device, ShaderLevel.Base, (ShaderType.VertexShader, "objects.vert.glsl"), (ShaderType.FragmentShader, "depth.frag.glsl"));
            CreateShadowMap(device);
        }

        if (_features.HasFlag(ObjectFieldFeatures.Reflections))
        {
            var width = Math.Max(1, (int)(target.Width * _settings.ReflectionScale));
            var height = Math.Max(1, (int)(target.Height * _settings.ReflectionScale));
            _reflection = RenderTarget.Create(device, width, height);
        }

        device.CheckError("Preparing the 3D scene");
    }

    private float HalfExtent => _settings.Grid * Spacing / 2f;

    public void Render(int frame)
    {
        var time = GpuMath.Time(frame);
        var half = HalfExtent;
        var angle = 0.6f + (time * 0.1f);
        var eye = new Vector3(MathF.Cos(angle) * half * 1.45f, half * 0.55f, MathF.Sin(angle) * half * 1.45f);
        var view = Matrix4x4.CreateLookAt(eye, new Vector3(0, Spacing * 0.4f, 0), Vector3.UnitY);
        var projection = GpuMath.Perspective(MathF.PI / 3f, _target.Width / (float)_target.Height, 0.1f, half * 6f);
        var viewProjection = view * projection;
        var sunAngle = 0.4f + (time * 0.05f);
        var sun = Vector3.Normalize(new Vector3(MathF.Cos(sunAngle) * 0.6f, 0.75f, MathF.Sin(sunAngle) * 0.6f));
        var lightView = Matrix4x4.CreateLookAt(sun * half * 3f, Vector3.Zero, Vector3.UnitY);
        var lightExtent = half * 1.3f;
        var lightViewProjection = lightView * GpuMath.Orthographic(-lightExtent, lightExtent, -lightExtent, lightExtent, 0.1f, half * 6f);
        UpdateLights(time, half);

        _gl.Enable(EnableCap.DepthTest);
        _gl.DepthFunc(DepthFunction.Less);
        _gl.Enable(EnableCap.CullFace);
        _gl.CullFace(TriangleFace.Back);
        _gl.Disable(EnableCap.Blend);
        var shadows = _features.HasFlag(ObjectFieldFeatures.Shadows);
        if (shadows)
        {
            _gl.BindFramebuffer(FramebufferTarget.Framebuffer, _shadowFramebuffer);
            _gl.Viewport(0, 0, (uint)_settings.ShadowMapSize, (uint)_settings.ShadowMapSize);
            _gl.Clear(ClearBufferMask.DepthBufferBit);
            _gl.Enable(EnableCap.PolygonOffsetFill);
            _gl.PolygonOffset(2f, 4f);
            _depth!.Use();
            SetTransform(_depth, lightViewProjection, lightViewProjection, time, 1f);
            DrawObjects(_depth);
            _gl.Disable(EnableCap.PolygonOffsetFill);
        }

        var fog = new Vector3(0.55f, 0.62f, 0.72f);
        if (_reflection is not null)
        {
            // Mirrored pass: the reflection flips the winding, so front faces become clockwise. No shadows (cheaper, as in games).
            _reflection.Bind();
            _gl.ClearColor(fog.X, fog.Y, fog.Z, 1f);
            _gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
            _gl.FrontFace(FrontFaceDirection.CW);
            _objects!.Use();
            SetTransform(_objects, viewProjection, lightViewProjection, time, -1f);
            SetLighting(_objects, eye, sun, fog, false);
            DrawObjects(_objects);
            _gl.FrontFace(FrontFaceDirection.Ccw);
        }

        _target.Bind();
        _gl.ClearColor(fog.X, fog.Y, fog.Z, 1f);
        _gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
        if (shadows)
        {
            _gl.ActiveTexture(TextureUnit.Texture1);
            _gl.BindTexture(TextureTarget.Texture2D, _shadowMap);
        }

        _objects!.Use();
        SetTransform(_objects, viewProjection, lightViewProjection, time, 1f);
        SetLighting(_objects, eye, sun, fog, shadows);
        DrawObjects(_objects);

        _floor!.Use();
        _floor.Set("uViewProj", viewProjection);
        _floor.Set("uLightViewProj", lightViewProjection);
        SetLighting(_floor, eye, sun, fog, shadows);
        _floor.Set("uTime", time);
        _floor.Set("uReflections", _reflection is null ? 0 : 1);
        if (_reflection is not null)
        {
            _gl.ActiveTexture(TextureUnit.Texture2);
            _gl.BindTexture(TextureTarget.Texture2D, _reflection.ColorTexture);
            _floor.Set("uViewport", new Vector2(_target.Width, _target.Height));
            _floor.Set("uReflectionTaps", _settings.ReflectionTaps);
        }

        _plane!.Draw();
        _gl.ActiveTexture(TextureUnit.Texture0);
    }

    public void Dispose()
    {
        _objects?.Dispose();
        _floor?.Dispose();
        _depth?.Dispose();
        _sphere?.Dispose();
        _torus?.Dispose();
        _plane?.Dispose();
        _reflection?.Dispose();
        if (_shadowFramebuffer != 0)
        {
            _gl.DeleteFramebuffer(_shadowFramebuffer);
            _gl.DeleteTexture(_shadowMap);
        }
    }

    private unsafe void CreateShadowMap(GpuDevice device)
    {
        var size = (uint)_settings.ShadowMapSize;
        if (_settings.ShadowMapSize > device.Info.MaxTextureSize)
        {
            throw new GpuWorkloadException($"A {size}×{size} shadow map exceeds the largest texture of this driver ({device.Info.MaxTextureSize}).");
        }

        _shadowMap = _gl.GenTexture();
        _gl.BindTexture(TextureTarget.Texture2D, _shadowMap);
        _gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.DepthComponent24, size, size, 0, PixelFormat.DepthComponent, PixelType.UnsignedInt, null);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)GLEnum.Linear);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)GLEnum.Linear);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)GLEnum.ClampToEdge);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)GLEnum.ClampToEdge);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureCompareMode, (int)GLEnum.CompareRefToTexture);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureCompareFunc, (int)GLEnum.Lequal);
        _gl.BindTexture(TextureTarget.Texture2D, 0);

        _shadowFramebuffer = _gl.GenFramebuffer();
        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, _shadowFramebuffer);
        _gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment, TextureTarget.Texture2D, _shadowMap, 0);
        var none = GLEnum.None;
        _gl.DrawBuffers(1, &none);
        _gl.ReadBuffer(GLEnum.None);
        device.CheckError("Allocating the shadow map");
        var status = _gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
        if (status != GLEnum.FramebufferComplete)
        {
            throw new GpuWorkloadException($"The shadow map framebuffer is incomplete ({status}).");
        }
    }

    private void SetTransform(ShaderProgram program, Matrix4x4 viewProjection, Matrix4x4 lightViewProjection, float time, float mirror)
    {
        program.Set("uViewProj", viewProjection);
        program.Set("uLightViewProj", lightViewProjection);
        program.Set("uTime", time);
        program.Set("uGrid", _settings.Grid);
        program.Set("uSpacing", Spacing);
        program.Set("uMirror", mirror);
    }

    private void SetLighting(ShaderProgram program, Vector3 eye, Vector3 sun, Vector3 fog, bool shadows)
    {
        program.Set("uCameraPos", eye);
        program.Set("uSunDirection", sun);
        program.Set("uSunColor", new Vector3(1.05f, 1f, 0.9f));
        program.Set("uLightCount", _settings.Lights);
        program.Set("uLightPos", _lightPositions);
        program.Set("uLightColor", _lightColors);
        program.Set("uShadows", shadows ? 1 : 0);
        program.Set("uPcfRadius", _settings.PcfRadius);
        program.Set("uShadowTexel", 1f / _settings.ShadowMapSize);
        program.Set("uFogColor", fog);
        program.Set("uFogDensity", 0.35f / HalfExtent);
    }

    private void DrawObjects(ShaderProgram program)
    {
        var objects = _settings.Grid * _settings.Grid;
        var spheres = (objects + 1) / 2;
        program.Set("uInstanceOffset", 0);
        _sphere!.Draw((uint)spheres);
        program.Set("uInstanceOffset", spheres);
        _torus!.Draw((uint)(objects - spheres));
    }

    private void UpdateLights(float time, float half)
    {
        for (var i = 0; i < _settings.Lights; i++)
        {
            var radius = half * (0.15f + (0.8f * Fraction(i * 0.618034f)));
            var speed = (0.25f + (0.35f * Fraction(i * 0.77f))) * (i % 2 == 0 ? 1 : -1);
            var phase = i * 2.3999632f;
            var height = Spacing * (0.9f + (0.9f * Fraction(i * 0.33f)));
            _lightPositions[i] = new Vector4(MathF.Cos(phase + (time * speed)) * radius, height, MathF.Sin(phase + (time * speed)) * radius, Spacing * 5f);
            var t = Fraction(i * 0.381966f);
            var color = new Vector3(0.55f) + (new Vector3(0.45f) * new Vector3(MathF.Cos(6.2831853f * t), MathF.Cos(6.2831853f * (t + 0.33f)), MathF.Cos(6.2831853f * (t + 0.67f))));
            _lightColors[i] = new Vector4(color, 7f);
        }
    }

    private static float Fraction(float x) => x - MathF.Floor(x);

    private sealed record Settings(int Grid, int Lights, int SphereSlices, int SphereStacks, int TorusSegments, int TorusSides, int ShadowMapSize, int PcfRadius, float ReflectionScale, int ReflectionTaps)
    {
        public static Settings For(GpuQualityPreset preset) => preset switch
        {
            GpuQualityPreset.Low => new(12, 4, 24, 16, 24, 10, 1024, 0, 0.5f, 2),
            GpuQualityPreset.Medium => new(16, 8, 32, 20, 32, 12, 2048, 1, 0.5f, 4),
            GpuQualityPreset.High => new(24, 16, 40, 24, 48, 16, 2048, 2, 1f, 6),
            GpuQualityPreset.Ultra => new(32, 24, 48, 32, 64, 20, 4096, 2, 1f, 8),
            _ => new(48, MaxLights, 64, 40, 80, 24, 4096, 3, 1f, 12),
        };
    }
}
