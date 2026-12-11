using System.Globalization;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Engine.Abstractions;
using HardwareBenchmark.Engine.Gpu.Context;
using HardwareBenchmark.Engine.Gpu.Rendering;
using HardwareBenchmark.Engine.Gpu.Scenes;

namespace HardwareBenchmark.Engine.Gpu.Tests;

/// <summary>
/// Renders an animated scene offscreen at the chosen preset and resolution and measures the frame rate (see
/// <see cref="FrameLoop"/>). Validation: frame <see cref="ValidationFrame"/> is rendered and read back before and
/// after the measurement; both must be identical and cover the expected part of the image, and scenes with a CPU
/// reference (ray tracing) must also match it.
/// </summary>
internal sealed class GpuSceneTest : GpuTest
{
    /// <summary>Frame used for validation: 1.5 s into the animation (every object is in view and moving).</summary>
    public const int ValidationFrame = 90;

    private readonly Func<IGpuScene> _createScene;

    public GpuSceneTest(TestDefinition definition, GpuFeature feature, GpuTestOptions options, GpuProbeResult probe, GpuApi? api, Func<IGpuScene> createScene)
        : base(definition, feature, options, probe, api)
    {
        _createScene = createScene ?? throw new ArgumentNullException(nameof(createScene));
    }

    protected override (int Width, int Height)? FrameSize => Options.Resolution.ToSize();

    protected override bool IsScoredConfiguration =>
        Options.Preset == GpuTestCatalog.ScoredPreset && Options.Resolution == GpuTestCatalog.ScoredResolution;

    protected override string NotScoredReason =>
        $"GPU scores are defined for the {GpuTestCatalog.ScoredPreset} preset at {GpuTestCatalog.ScoredResolution.ToLabel()}; this {Options.Preset} {Options.Resolution.ToLabel()} result is informational (compare it with results of the same preset and resolution).";

    protected override IReadOnlyDictionary<string, string> ConfigurationParameters
    {
        get
        {
            var (width, height) = Options.Resolution.ToSize();
            return new Dictionary<string, string>
            {
                ["preset"] = Options.Preset.ToString(),
                ["resolution"] = string.Create(CultureInfo.InvariantCulture, $"{width}x{height}"),
            };
        }
    }

    protected override GpuMeasurement Measure(GpuDevice device, TestExecutionContext context)
    {
        var token = context.CancellationToken;
        var (width, height) = Options.Resolution.ToSize();
        using var target = RenderTarget.Create(device, width, height);
        using var scene = _createScene();
        scene.Initialize(device, target);

        // Reference frame, rendered and checked before anything is measured.
        var before = RenderValidationFrame(device, target, scene);
        var reference = scene.Verify(before, ValidationFrame);
        token.ThrowIfCancellationRequested();

        var frames = FrameLoop.Run(device.Gl, scene.Render, LoopSettings(context.Profile), ProgressReporter(context.Progress), token);
        device.CheckError("Rendering the measured frames");
        var after = RenderValidationFrame(device, target, scene);

        var statistics = FrameStatistics.Compute(frames.Seconds, context.Profile.Iterations);
        var (status, message) = Validate(scene, before, after, reference);
        var info = new Dictionary<string, string>(scene.Info)
        {
            ["frames"] = statistics.Frames.ToString(CultureInfo.InvariantCulture),
            ["measuredSeconds"] = Format(frames.MeasuredDuration.TotalSeconds, "F3"),
            ["warmUpFrames"] = frames.WarmUpFrames.ToString(CultureInfo.InvariantCulture),
            ["warmUpSeconds"] = Format(frames.WarmUpDuration.TotalSeconds, "F3"),
            ["framesInFlight"] = FrameLoop.MaxFramesInFlight.ToString(CultureInfo.InvariantCulture),
            ["presentation"] = "offscreen framebuffer, no swap (VSync cannot apply)",
            ["validationFrame"] = ValidationFrame.ToString(CultureInfo.InvariantCulture),
            ["validationFrameHash"] = before.Hash,
            ["validationFrameCoverage"] = Format(before.Coverage, "F4"),
        };

        var warnings = new List<string>();
        if (frames.StoppedByTimeLimit)
        {
            warnings.Add(string.Create(CultureInfo.InvariantCulture, $"Only {statistics.Frames} frames completed within the time limit: too few for stable statistics on this renderer (try a lower preset or resolution)."));
        }

        return new GpuMeasurement
        {
            Values = statistics.IterationRates,
            Validation = status,
            ValidationMessage = message,
            Info = info,
            Metrics = statistics.FrameMetrics(),
            Series = [statistics.FrameTimeSeries],
            Warnings = warnings,
        };
    }

    private static FrameCapture RenderValidationFrame(GpuDevice device, RenderTarget target, IGpuScene scene)
    {
        scene.Render(ValidationFrame);
        FrameLoop.Finish(device.Gl);
        device.CheckError("Rendering the validation frame");
        return target.Capture();
    }

    private static (ValidationStatus Status, string Message) Validate(IGpuScene scene, FrameCapture before, FrameCapture after, SceneCheck? reference)
    {
        if (before.Coverage < scene.MinimumCoverage)
        {
            return (ValidationStatus.Failed, string.Create(CultureInfo.InvariantCulture,
                $"Frame {ValidationFrame} has drawn pixels on {before.Coverage:P1} of the image; a correct frame covers at least {scene.MinimumCoverage:P0} (the scene was not rendered correctly)."));
        }

        if (reference is { Passed: false })
        {
            return (ValidationStatus.Failed, reference.Message);
        }

        if (!string.Equals(before.Hash, after.Hash, StringComparison.Ordinal))
        {
            return (ValidationStatus.Failed,
                $"Frame {ValidationFrame} came out different after the measurement ({before.Hash} then {after.Hash}): the GPU did not produce the same image twice (possible instability or driver fault).");
        }

        return reference is { Passed: true }
            ? (ValidationStatus.Passed, $"{reference.Message} Frame {ValidationFrame} identical before and after the measurement.")
            : (ValidationStatus.Unverified, string.Create(CultureInfo.InvariantCulture,
                $"Frame {ValidationFrame} identical before and after the measurement ({before.Coverage:P0} of the image drawn); this scene has no independent reference image."));
    }
}
