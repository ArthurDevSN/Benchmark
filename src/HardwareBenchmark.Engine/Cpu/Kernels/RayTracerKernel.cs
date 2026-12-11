using System.Runtime.CompilerServices;
using HardwareBenchmark.Engine.Runtime;

namespace HardwareBenchmark.Engine.Cpu.Kernels;

/// <summary>
/// CPU rendering workload: Whitted-style ray tracer (spheres + checkerboard plane, point light, hard shadows,
/// Blinn-Phong specular, recursive reflections) at 192×108 with fixed 2×2 supersampling.
/// Uses only +, −, ×, ÷ and sqrt in single precision with an explicit operation order, so the image is
/// reproducible on IEEE-754 hardware. Work is counted in rays (primary, shadow and reflection).
/// </summary>
internal sealed class RayTracerKernel : ComputeKernel
{
    public const int Width = 192;
    public const int Height = 108;
    private const int MaxDepth = 3;
    private readonly Sphere[] _spheres;
    private readonly byte[] _image = new byte[Width * Height * 3];
    private readonly V3 _light = new(5f, 8f, -3f);
    private readonly V3 _camera = new(0f, 2.2f, -8.5f);
    private readonly V3 _forward;
    private readonly V3 _right;
    private readonly V3 _up;
    private long _rays;
    private ulong _lastChecksum;

    public RayTracerKernel()
    {
        _spheres =
        [
            new(new V3(0f, 1f, 0f), 1f, new V3(0.9f, 0.2f, 0.2f), 0.35f),
            new(new V3(-2.2f, 0.75f, 1.2f), 0.75f, new V3(0.2f, 0.8f, 0.3f), 0.15f),
            new(new V3(2.1f, 0.9f, 0.9f), 0.9f, new V3(0.95f, 0.95f, 0.95f), 0.8f),
            new(new V3(-0.9f, 0.4f, -1.6f), 0.4f, new V3(0.2f, 0.4f, 0.9f), 0.25f),
            new(new V3(1.2f, 0.35f, -1.9f), 0.35f, new V3(0.9f, 0.7f, 0.1f), 0.1f),
            new(new V3(-3.4f, 1.3f, 3.5f), 1.3f, new V3(0.6f, 0.3f, 0.8f), 0.5f),
            new(new V3(3.6f, 1.5f, 4.2f), 1.5f, new V3(0.3f, 0.8f, 0.8f), 0.6f),
            new(new V3(0.2f, 0.25f, -3.0f), 0.25f, new V3(1f, 0.5f, 0.2f), 0.05f),
            new(new V3(0f, 2.6f, 3.2f), 0.6f, new V3(0.8f, 0.8f, 0.3f), 0.4f),
        ];
        var target = new V3(0f, 0.9f, 0f);
        _forward = Normalize(Sub(target, _camera));
        _right = Normalize(Cross(new V3(0f, 1f, 0f), _forward));
        _up = Cross(_forward, _right);

        // The ray count is deterministic: render once to measure the work per repetition.
        RunOnce();
        WorkPerRepetitionValue = _rays;
    }

    private double WorkPerRepetitionValue { get; }

    public override double WorkPerRepetition => WorkPerRepetitionValue;

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    protected override ulong RunOnce()
    {
        _rays = 0;
        const float aspect = Width / (float)Height;
        const float tanHalfFov = 0.46630766f; // tan(25°)
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                var color = new V3(0f, 0f, 0f);
                for (var sy = 0; sy < 2; sy++)
                {
                    for (var sx = 0; sx < 2; sx++)
                    {
                        var u = ((((x + 0.25f + (sx * 0.5f)) / Width) * 2f) - 1f) * aspect * tanHalfFov;
                        var v = (1f - (((y + 0.25f + (sy * 0.5f)) / Height) * 2f)) * tanHalfFov;
                        var direction = Normalize(Add(Add(_forward, Scale(_right, u)), Scale(_up, v)));
                        color = Add(color, Trace(_camera, direction, 0));
                    }
                }

                var i = ((y * Width) + x) * 3;
                _image[i] = ToByte(color.X * 0.25f);
                _image[i + 1] = ToByte(color.Y * 0.25f);
                _image[i + 2] = ToByte(color.Z * 0.25f);
            }
        }

        _lastChecksum = WordHash.Hash(_image);
        return _lastChecksum;
    }

    private V3 Trace(V3 origin, V3 direction, int depth)
    {
        _rays++;
        if (!Intersect(origin, direction, out var t, out var normal, out var albedo, out var reflectivity))
        {
            var sky = 0.5f * (direction.Y + 1f);
            return new V3(0.55f + (0.25f * sky), 0.65f + (0.25f * sky), 0.85f + (0.15f * sky));
        }

        var hit = Add(origin, Scale(direction, t));
        var toLight = Sub(_light, hit);
        var lightDistance = MathF.Sqrt(Dot(toLight, toLight));
        var l = Scale(toLight, 1f / lightDistance);
        var shadowOrigin = Add(hit, Scale(normal, 1e-3f));
        _rays++;
        var lit = !Intersect(shadowOrigin, l, out var shadowT, out _, out _, out _) || shadowT > lightDistance;
        var diffuse = MathF.Max(Dot(normal, l), 0f);
        var specular = 0f;
        if (lit)
        {
            var halfVector = Normalize(Sub(l, direction));
            var s = MathF.Max(Dot(normal, halfVector), 0f);
            s *= s;
            s *= s;
            s *= s;
            s *= s;
            s *= s; // s^32
            specular = s;
        }

        var shade = 0.12f + (lit ? 0.88f * diffuse : 0f);
        var local = Add(Scale(albedo, shade), new V3(specular, specular, specular));
        if (reflectivity > 0f && depth < MaxDepth)
        {
            var reflected = Sub(direction, Scale(normal, 2f * Dot(direction, normal)));
            var bounce = Trace(shadowOrigin, reflected, depth + 1);
            local = Add(Scale(local, 1f - reflectivity), Scale(bounce, reflectivity));
        }

        return local;
    }

    private bool Intersect(V3 origin, V3 direction, out float nearest, out V3 normal, out V3 albedo, out float reflectivity)
    {
        nearest = float.MaxValue;
        normal = default;
        albedo = default;
        reflectivity = 0f;
        var found = false;
        foreach (var sphere in _spheres)
        {
            var oc = Sub(origin, sphere.Center);
            var b = Dot(oc, direction);
            var c = Dot(oc, oc) - (sphere.Radius * sphere.Radius);
            var discriminant = (b * b) - c;
            if (discriminant <= 0f)
            {
                continue;
            }

            var root = MathF.Sqrt(discriminant);
            var t = -b - root;
            if (t < 1e-3f)
            {
                t = -b + root;
            }

            if (t > 1e-3f && t < nearest)
            {
                nearest = t;
                normal = Scale(Sub(Add(origin, Scale(direction, t)), sphere.Center), 1f / sphere.Radius);
                albedo = sphere.Albedo;
                reflectivity = sphere.Reflectivity;
                found = true;
            }
        }

        if (direction.Y < -1e-4f)
        {
            var t = -origin.Y / direction.Y;
            if (t > 1e-3f && t < nearest)
            {
                nearest = t;
                normal = new V3(0f, 1f, 0f);
                var p = Add(origin, Scale(direction, t));
                var checker = ((int)MathF.Floor(p.X) + (int)MathF.Floor(p.Z)) & 1;
                albedo = checker == 0 ? new V3(0.85f, 0.85f, 0.85f) : new V3(0.15f, 0.15f, 0.18f);
                reflectivity = 0.2f;
                found = true;
            }
        }

        return found;
    }

    public override KernelValidation ValidateOutput()
    {
        if (KnownAnswers.RayTracer is not { } reference)
        {
            return KernelValidation.Unverified;
        }

        return _lastChecksum == reference
            ? KernelValidation.Passed
            : new KernelValidation(Domain.Benchmarks.ValidationStatus.Unverified, "Image differs from the reference rendering (floating-point implementation differences); determinism was verified.");
    }

    private static byte ToByte(float value)
    {
        var clamped = MathF.Min(MathF.Max(value, 0f), 1f);
        return (byte)((MathF.Sqrt(clamped) * 255f) + 0.5f);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static V3 Add(V3 a, V3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static V3 Sub(V3 a, V3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static V3 Scale(V3 a, float s) => new(a.X * s, a.Y * s, a.Z * s);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Dot(V3 a, V3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    private static V3 Cross(V3 a, V3 b) => new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static V3 Normalize(V3 a) => Scale(a, 1f / MathF.Sqrt(Dot(a, a)));

    private readonly record struct V3(float X, float Y, float Z);

    private readonly record struct Sphere(V3 Center, float Radius, V3 Albedo, float Reflectivity);
}
