using System.Diagnostics;
using System.Globalization;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Engine.Abstractions;
using HardwareBenchmark.Engine.Gpu.Context;
using HardwareBenchmark.Engine.Gpu.Rendering;
using HardwareBenchmark.Engine.Gpu.Scenes;
using HardwareBenchmark.Engine.Gpu.Tests;
using HardwareBenchmark.Engine.Stress;

namespace HardwareBenchmark.Engine.Gpu.Stress;

/// <summary>
/// GPU load: the shadowed 3D scene rendered continuously offscreen (at most two frames in flight, no presentation).
/// Every 240 frames, and at least every 10 seconds, the validation frame is rendered again and compared bit for bit
/// with the reference captured at start: any difference counts as an error (instability, memory corruption, driver
/// fault). Throughput is the frame rate.
/// </summary>
internal sealed class GpuStressWorkload : ThreadedStressWorkload
{
    private const int VerificationFrames = 240;
    private const int AnimationFrames = 3600;
    private static readonly TimeSpan VerificationPeriod = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan FrameTimeout = TimeSpan.FromSeconds(120);

    private readonly GpuTestOptions _options;
    private readonly GpuApi? _api;
    private readonly Dictionary<string, string> _info = new(StringComparer.Ordinal);
    private readonly List<string> _warnings = [];

    public GpuStressWorkload(GpuTestOptions options, GpuApi? api, Action<string>? log)
        : base(1, false, log)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _api = api;
    }

    public override StressComponent Component => StressComponent.Gpu;
    public override string Name => "GPU (3D scene with shadows)";
    public override string Unit => "FPS";
    public override string ErrorDescription => "Validation frame different from the reference frame";

    /// <summary>Filled by the worker before it reports ready (read after <see cref="ThreadedStressWorkload.Start"/>).</summary>
    public override IReadOnlyDictionary<string, string> Info => _info;

    /// <summary>Filled with <see cref="Info"/> (software or virtual renderer).</summary>
    public override IReadOnlyList<string> Warnings => _warnings;

    protected override void RunWorker(WorkerContext context)
    {
        var diagnostics = new List<string>();
        using var gpu = GpuContextFactory.Create(_api, diagnostics);
        var info = GpuApiInfo.Query(gpu);
        var size = _options.Resolution.ToSize();
        var availability = GpuAvailability.Check(new GpuProbeResult { Info = info }, _options, GpuFeature.Graphics, size);
        if (!availability.IsSupported)
        {
            throw new GpuUnavailableException(availability.Reason ?? "The GPU workload cannot run on this renderer.");
        }

        var device = new GpuDevice(gpu.Gl, info);
        using var target = RenderTarget.Create(device, size.Width, size.Height);
        using var scene = new ObjectFieldScene(_options.Preset, ObjectFieldFeatures.Shadows);
        scene.Initialize(device, target);
        var reference = RenderValidationFrame(device, target, scene);
        if (reference.Coverage < scene.MinimumCoverage)
        {
            throw new GpuWorkloadException(string.Create(CultureInfo.InvariantCulture,
                $"The reference frame has drawn pixels on {reference.Coverage:P1} of the image (at least {scene.MinimumCoverage:P0} expected): the renderer does not draw the scene correctly."));
        }

        foreach (var pair in scene.Info)
        {
            _info[pair.Key] = pair.Value;
        }

        _info["api"] = info.VersionLabel;
        _info["renderer"] = info.Renderer;
        _info["rendererClass"] = info.RendererClass.ToString();
        _info["preset"] = _options.Preset.ToString();
        _info["resolution"] = string.Create(CultureInfo.InvariantCulture, $"{size.Width}x{size.Height}");
        _info["verification"] = $"frame {GpuSceneTest.ValidationFrame} re-rendered every {VerificationFrames} frames (at least every {VerificationPeriod.TotalSeconds:F0} s) and compared bit for bit with the reference";
        _info["referenceFrameHash"] = reference.Hash;
        switch (info.RendererClass)
        {
            case GpuRendererClass.Software:
                _warnings.Add($"The GPU load runs on a software renderer ({info.Renderer}): it loads the CPU, not a GPU.");
                break;
            case GpuRendererClass.Virtual:
                _warnings.Add($"The GPU load runs on a virtual GPU ({info.Renderer}): the host GPU is loaded through the virtualization layer.");
                break;
        }

        context.SignalReady(1.0);

        var fences = new FenceQueue(device.Gl, FrameTimeout, context.Token);
        try
        {
            var frame = 0;
            var sinceVerification = Stopwatch.StartNew();
            while (!context.IsStopping)
            {
                scene.Render(frame % AnimationFrames);
                frame++;
                fences.Push();
                while (fences.Count >= FrameLoop.MaxFramesInFlight)
                {
                    fences.WaitOldest();
                    context.Completed(0);
                }

                if (frame % VerificationFrames == 0 || sinceVerification.Elapsed >= VerificationPeriod)
                {
                    while (fences.Count > 0)
                    {
                        fences.WaitOldest();
                        context.Completed(0);
                    }

                    var capture = RenderValidationFrame(device, target, scene);
                    if (!string.Equals(capture.Hash, reference.Hash, StringComparison.Ordinal))
                    {
                        context.AddErrors(1);
                    }

                    sinceVerification.Restart();
                }
            }
        }
        finally
        {
            fences.Clear();
        }
    }

    private static FrameCapture RenderValidationFrame(GpuDevice device, RenderTarget target, IGpuScene scene)
    {
        scene.Render(GpuSceneTest.ValidationFrame);
        FrameLoop.Finish(device.Gl);
        device.CheckError("Rendering the validation frame");
        return target.Capture();
    }
}

/// <summary>GPU stress source. Availability follows the benchmark rules (software renderers only when allowed).</summary>
public sealed class GpuStressWorkloadSource : IStressWorkloadSource
{
    public StressComponent Component => StressComponent.Gpu;

    public TestAvailability CheckAvailability(EngineEnvironment environment, StressWorkloadOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!ApiNames.TryParse(options.Gpu.PreferredApi, out var api))
        {
            return TestAvailability.Unsupported($"Unknown graphics API \"{options.Gpu.PreferredApi}\": use OpenGL or OpenGL ES.");
        }

        return GpuAvailability.Check(GpuProbe.Probe(api), options.Gpu, GpuFeature.Graphics, options.Gpu.Resolution.ToSize());
    }

    public IStressWorkload Create(StressWorkloadOptions options, EngineEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new GpuStressWorkload(options.Gpu, GpuTestPlanSource.ParseApi(options.Gpu.PreferredApi), options.Log);
    }
}
