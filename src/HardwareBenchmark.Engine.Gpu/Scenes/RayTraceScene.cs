using System.Globalization;
using System.Numerics;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Engine.Gpu.Rendering;
using Silk.NET.OpenGL;

namespace HardwareBenchmark.Engine.Gpu.Scenes;

/// <summary>
/// Ray tracing in a fragment shader: analytic spheres over a checkered plane, hard sun shadows and mirror bounces,
/// with fixed super-sampling at the highest presets. Pure arithmetic load (no textures, no geometry). This is shader
/// ray tracing on the programmable pipeline, not hardware-accelerated ray tracing (no RT cores, no ray tracing API).
/// <para>The same algorithm is implemented on the CPU (<see cref="Reference"/>) to verify sampled pixels of the
/// validation frame: a wrong result from the GPU's arithmetic fails the test.</para>
/// </summary>
internal sealed class RayTraceScene : IGpuScene
{
    private const int MaxSpheres = 32;
    private const float TanHalfFov = 0.57735026f; // tan(30°)
    private const int MaxChannelDifference = 4;
    private const double RequiredMatchFraction = 0.97;

    private readonly Settings _settings;
    private readonly Vector4[] _spheres;
    private readonly Vector4[] _materials;
    private GL _gl = null!;
    private RenderTarget _target = null!;
    private ShaderProgram? _program;
    private EmptyVertexArray? _vertexArray;

    public RayTraceScene(GpuQualityPreset preset)
    {
        _settings = Settings.For(preset);
        _spheres = new Vector4[_settings.Spheres];
        _materials = new Vector4[_settings.Spheres];
        Info = new Dictionary<string, string>
        {
            ["spheres"] = _settings.Spheres.ToString(CultureInfo.InvariantCulture),
            ["bounces"] = _settings.Bounces.ToString(CultureInfo.InvariantCulture),
            ["samplesPerPixel"] = _settings.Samples.ToString(CultureInfo.InvariantCulture),
            ["method"] = "fragment shader ray tracing (analytic intersections); not hardware ray tracing",
            ["validation"] = string.Create(CultureInfo.InvariantCulture, $"CPU reference on a grid of sampled pixels, ±{MaxChannelDifference}/255 per channel, ≥{RequiredMatchFraction:P0} must match"),
        };
    }

    public IReadOnlyDictionary<string, string> Info { get; }

    public double MinimumCoverage => 0.5;

    public void Initialize(GpuDevice device, RenderTarget target)
    {
        _gl = device.Gl;
        _target = target;
        _program = ShaderProgram.Create(device, ShaderLevel.Base, (ShaderType.VertexShader, "fullscreen.vert.glsl"), (ShaderType.FragmentShader, "raytrace.frag.glsl"));
        _vertexArray = new EmptyVertexArray(_gl);
    }

    public void Render(int frame)
    {
        var scene = Reference.Create(_settings, GpuMath.Time(frame), _target.Width, _target.Height, _spheres, _materials);
        _target.Bind();
        _gl.Disable(EnableCap.DepthTest);
        _gl.Disable(EnableCap.CullFace);
        _gl.Disable(EnableCap.Blend);
        _program!.Use();
        _program.Set("uResolution", new Vector2(_target.Width, _target.Height));
        _program.Set("uEye", scene.Eye);
        _program.Set("uRight", scene.Right);
        _program.Set("uUp", scene.Up);
        _program.Set("uForward", scene.Forward);
        _program.Set("uTanHalfFov", TanHalfFov);
        _program.Set("uSphereCount", _settings.Spheres);
        _program.Set("uSpheres", _spheres);
        _program.Set("uMaterials", _materials);
        _program.Set("uBounces", _settings.Bounces);
        _program.Set("uSamples", _settings.Samples);
        _program.Set("uSun", Reference.Sun);
        _vertexArray!.Bind();
        _gl.DrawArrays(PrimitiveType.Triangles, 0, 3);
    }

    public SceneCheck? Verify(FrameCapture capture, int frame)
    {
        ArgumentNullException.ThrowIfNull(capture);
        var spheres = new Vector4[_settings.Spheres];
        var materials = new Vector4[_settings.Spheres];
        var scene = Reference.Create(_settings, GpuMath.Time(frame), capture.Width, capture.Height, spheres, materials);
        const int Columns = 24;
        const int Rows = 16;
        var mismatches = 0;
        var worst = 0;
        for (var row = 0; row < Rows; row++)
        {
            for (var column = 0; column < Columns; column++)
            {
                var x = (int)((column + 0.37) * capture.Width / Columns);
                var y = (int)((row + 0.61) * capture.Height / Rows);
                var expected = scene.Pixel(x, y);
                var (r, g, b) = capture.Pixel(x, y);
                var difference = Math.Max(Math.Abs(r - expected.R), Math.Max(Math.Abs(g - expected.G), Math.Abs(b - expected.B)));
                worst = Math.Max(worst, difference);
                if (difference > MaxChannelDifference)
                {
                    mismatches++;
                }
            }
        }

        var total = Columns * Rows;
        var matched = (total - mismatches) / (double)total;
        var message = string.Create(CultureInfo.InvariantCulture, $"{total - mismatches}/{total} sampled pixels match the CPU reference within ±{MaxChannelDifference}/255 (largest difference {worst}).");
        return new SceneCheck(matched >= RequiredMatchFraction, message);
    }

    public void Dispose()
    {
        _program?.Dispose();
        _vertexArray?.Dispose();
    }

    internal sealed record Settings(int Spheres, int Bounces, int Samples)
    {
        public static Settings For(GpuQualityPreset preset) => preset switch
        {
            GpuQualityPreset.Low => new(8, 1, 1),
            GpuQualityPreset.Medium => new(12, 2, 1),
            GpuQualityPreset.High => new(16, 3, 1),
            GpuQualityPreset.Ultra => new(24, 4, 2),
            _ => new(MaxSpheres, 5, 4),
        };
    }

    /// <summary>The scene state of one frame and a CPU implementation of raytrace.frag.glsl (single precision).</summary>
    internal sealed class Reference
    {
        public static readonly Vector3 Sun = Vector3.Normalize(new Vector3(0.5f, 0.8f, 0.3f));

        private readonly Settings _settings;
        private readonly Vector4[] _spheres;
        private readonly Vector4[] _materials;
        private readonly int _width;
        private readonly int _height;

        private Reference(Settings settings, Vector4[] spheres, Vector4[] materials, int width, int height, Vector3 eye, Vector3 forward)
        {
            _settings = settings;
            _spheres = spheres;
            _materials = materials;
            _width = width;
            _height = height;
            Eye = eye;
            Forward = forward;
            Right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
            Up = Vector3.Cross(Right, forward);
        }

        public Vector3 Eye { get; }
        public Vector3 Forward { get; }
        public Vector3 Right { get; }
        public Vector3 Up { get; }

        /// <summary>Fills <paramref name="spheres"/> (centre, radius) and <paramref name="materials"/> (albedo, reflectivity) for time <paramref name="time"/>.</summary>
        public static Reference Create(Settings settings, float time, int width, int height, Vector4[] spheres, Vector4[] materials)
        {
            for (var i = 0; i < settings.Spheres; i++)
            {
                var ring = i % 3;
                var orbit = 1.8f + (1.6f * ring);
                var direction = ring % 2 == 0 ? 1f : -1f;
                var angle = (i * 2.3999632f) + (time * (0.3f + (0.1f * ring)) * direction);
                var radius = 0.45f + (0.35f * Fraction(i * 0.618034f));
                var y = radius + (0.25f * (1f + MathF.Sin((time * 1.3f) + i)));
                spheres[i] = new Vector4(MathF.Cos(angle) * orbit, y, MathF.Sin(angle) * orbit, radius);
                var t = Fraction(i * 0.381966f);
                var albedo = new Vector3(0.55f) + (new Vector3(0.45f) * new Vector3(MathF.Cos(6.2831853f * t), MathF.Cos(6.2831853f * (t + 0.33f)), MathF.Cos(6.2831853f * (t + 0.67f))));
                materials[i] = new Vector4(albedo, 0.15f + (0.6f * Fraction(i * 0.7548776f)));
            }

            var cameraAngle = time * 0.08f;
            var eye = new Vector3(MathF.Cos(cameraAngle) * 9.5f, 3.2f, MathF.Sin(cameraAngle) * 9.5f);
            var forward = Vector3.Normalize(new Vector3(0, 0.8f, 0) - eye);
            return new Reference(settings, spheres, materials, width, height, eye, forward);
        }

        /// <summary>Expected 8-bit colour of pixel (x, y), y counted from the bottom row.</summary>
        public (int R, int G, int B) Pixel(int x, int y)
        {
            var sum = Vector3.Zero;
            var aspect = _width / (float)_height;
            for (var s = 0; s < _settings.Samples; s++)
            {
                var offset = _settings.Samples == 1 ? Vector2.Zero : new Vector2((s & 1) - 0.5f, ((s >> 1) & 1) - 0.5f) * 0.5f;
                var ndcX = ((x + 0.5f + offset.X) / _width * 2f) - 1f;
                var ndcY = ((y + 0.5f + offset.Y) / _height * 2f) - 1f;
                var rd = Vector3.Normalize(Forward + (Right * (ndcX * aspect * TanHalfFov)) + (Up * (ndcY * TanHalfFov)));
                sum += Trace(Eye, rd);
            }

            var color = sum / _settings.Samples;
            return (Quantize(color.X), Quantize(color.Y), Quantize(color.Z));
        }

        private static int Quantize(float linear) => (int)MathF.Round(Math.Clamp(MathF.Pow(MathF.Max(linear, 0f), 1f / 2.2f), 0f, 1f) * 255f);

        private Vector3 Trace(Vector3 ro, Vector3 rd)
        {
            var color = Vector3.Zero;
            var throughput = Vector3.One;
            for (var bounce = 0; bounce <= _settings.Bounces; bounce++)
            {
                if (!Nearest(ro, rd, out var t, out var n, out var albedo, out var reflectivity))
                {
                    color += throughput * Sky(rd);
                    break;
                }

                var p = ro + (rd * t) + (n * 1e-3f);
                var ndl = MathF.Max(Vector3.Dot(n, Sun), 0f);
                var lit = ndl > 0f && !Occluded(p, Sun) ? ndl : 0f;
                color += throughput * albedo * (0.12f + (0.88f * lit)) * (1f - reflectivity);
                throughput *= albedo * reflectivity;
                ro = p;
                rd = Vector3.Reflect(rd, n);
                if (MathF.Max(throughput.X, MathF.Max(throughput.Y, throughput.Z)) < 0.01f)
                {
                    break;
                }
            }

            return color;
        }

        private bool Nearest(Vector3 ro, Vector3 rd, out float hit, out Vector3 normal, out Vector3 albedo, out float reflectivity)
        {
            hit = 1e9f;
            var index = -1;
            for (var i = 0; i < _settings.Spheres; i++)
            {
                var center = new Vector3(_spheres[i].X, _spheres[i].Y, _spheres[i].Z);
                var oc = ro - center;
                var b = Vector3.Dot(oc, rd);
                var c = Vector3.Dot(oc, oc) - (_spheres[i].W * _spheres[i].W);
                var h = (b * b) - c;
                if (h > 0f)
                {
                    var t = -b - MathF.Sqrt(h);
                    if (t > 1e-3f && t < hit)
                    {
                        hit = t;
                        index = i;
                    }
                }
            }

            if (rd.Y < -1e-6f)
            {
                var t = -ro.Y / rd.Y;
                if (t > 1e-3f && t < hit)
                {
                    hit = t;
                    index = -2;
                }
            }

            normal = Vector3.Zero;
            albedo = Vector3.Zero;
            reflectivity = 0;
            if (index == -1)
            {
                return false;
            }

            var p = ro + (rd * hit);
            if (index == -2)
            {
                normal = Vector3.UnitY;
                var checker = Modulo(MathF.Floor(p.X) + MathF.Floor(p.Z), 2f);
                albedo = Vector3.Lerp(new Vector3(0.25f), new Vector3(0.85f), checker);
                reflectivity = 0.25f;
            }
            else
            {
                var sphere = _spheres[index];
                normal = (p - new Vector3(sphere.X, sphere.Y, sphere.Z)) / sphere.W;
                albedo = new Vector3(_materials[index].X, _materials[index].Y, _materials[index].Z);
                reflectivity = _materials[index].W;
            }

            return true;
        }

        private bool Occluded(Vector3 ro, Vector3 rd)
        {
            for (var i = 0; i < _settings.Spheres; i++)
            {
                var oc = ro - new Vector3(_spheres[i].X, _spheres[i].Y, _spheres[i].Z);
                var b = Vector3.Dot(oc, rd);
                var c = Vector3.Dot(oc, oc) - (_spheres[i].W * _spheres[i].W);
                var h = (b * b) - c;
                if (h > 0f && -b - MathF.Sqrt(h) > 1e-3f)
                {
                    return true;
                }
            }

            return false;
        }

        private static Vector3 Sky(Vector3 rd)
        {
            var t = 0.5f * (rd.Y + 1f);
            var color = Vector3.Lerp(new Vector3(0.90f, 0.85f, 0.80f), new Vector3(0.35f, 0.55f, 0.90f), t);
            return color + (new Vector3(4f) * MathF.Pow(MathF.Max(Vector3.Dot(rd, Sun), 0f), 256f));
        }

        // GLSL mod(): x - y * floor(x / y) (differs from the C# remainder for negative values).
        private static float Modulo(float x, float y) => x - (y * MathF.Floor(x / y));

        private static float Fraction(float x) => x - MathF.Floor(x);
    }
}
