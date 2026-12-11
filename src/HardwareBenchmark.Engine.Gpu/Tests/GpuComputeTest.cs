using System.Diagnostics;
using System.Globalization;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Statistics;
using HardwareBenchmark.Engine.Abstractions;
using HardwareBenchmark.Engine.Gpu.Compute;
using HardwareBenchmark.Engine.Gpu.Context;
using HardwareBenchmark.Engine.Gpu.Rendering;

namespace HardwareBenchmark.Engine.Gpu.Tests;

/// <summary>
/// Measures a compute or transfer workload. Steps are grouped into batches of about 10 ms between fences (so the
/// synchronization cost stays negligible) and the batches are timed by the same fence loop as the frames. The
/// workload is validated from a fixed state before and after the measurement; both checks must pass and agree.
/// </summary>
internal sealed class GpuComputeTest : GpuTest
{
    private const double TargetBatchSeconds = 0.010;
    private const int MaxStepsPerBatch = 4096;
    private const int CalibrationSteps = 3;

    private readonly Func<IGpuComputeWorkload> _createWorkload;

    public GpuComputeTest(TestDefinition definition, GpuFeature feature, GpuTestOptions options, GpuProbeResult probe, GpuApi? api, Func<IGpuComputeWorkload> createWorkload)
        : base(definition, feature, options, probe, api)
    {
        _createWorkload = createWorkload ?? throw new ArgumentNullException(nameof(createWorkload));
    }

    protected override GpuMeasurement Measure(GpuDevice device, TestExecutionContext context)
    {
        var gl = device.Gl;
        var token = context.CancellationToken;
        using var workload = _createWorkload();
        workload.Initialize(device);
        var before = CheckedStep(device, workload);
        token.ThrowIfCancellationRequested();

        // Calibration: the fastest of a few single steps (each followed by glFinish) sizes the batches.
        var fastest = double.MaxValue;
        for (var i = 0; i < CalibrationSteps; i++)
        {
            var start = Stopwatch.GetTimestamp();
            workload.Step();
            FrameLoop.Finish(gl);
            fastest = Math.Min(fastest, Stopwatch.GetElapsedTime(start).TotalSeconds);
        }

        device.CheckError("Calibrating the workload");
        var steps = (int)Math.Clamp(Math.Ceiling(TargetBatchSeconds / Math.Max(fastest, 1e-7)), 1, MaxStepsPerBatch);
        var batches = FrameLoop.Run(
            gl,
            _ =>
            {
                for (var s = 0; s < steps; s++)
                {
                    workload.Step();
                }
            },
            LoopSettings(context.Profile),
            ProgressReporter(context.Progress),
            token);
        device.CheckError("Running the measured steps");
        var after = CheckedStep(device, workload);

        var statistics = FrameStatistics.Compute(batches.Seconds, context.Profile.Iterations);
        var scale = steps * workload.WorkPerStep / workload.UnitDivisor;
        var values = statistics.IterationRates.Select(rate => rate * scale).ToArray();
        var median = SampleStatistics.Compute(values).Median;
        var metrics = workload.ExtraMetrics(median, token);
        device.CheckError("Measuring the additional metrics");

        var info = new Dictionary<string, string>(workload.Info)
        {
            ["stepsPerBatch"] = steps.ToString(CultureInfo.InvariantCulture),
            ["batches"] = statistics.Frames.ToString(CultureInfo.InvariantCulture),
            ["secondsPerStep"] = Format(batches.Seconds.Sum() / (batches.Seconds.Length * (double)steps)),
            ["calibrationSecondsPerStep"] = Format(fastest),
            ["measuredSeconds"] = Format(batches.MeasuredDuration.TotalSeconds, "F3"),
            ["warmUpBatches"] = batches.WarmUpFrames.ToString(CultureInfo.InvariantCulture),
            ["warmUpSeconds"] = Format(batches.WarmUpDuration.TotalSeconds, "F3"),
            ["validationHash"] = before.Hash,
        };

        var warnings = new List<string>();
        if (batches.StoppedByTimeLimit)
        {
            warnings.Add(string.Create(CultureInfo.InvariantCulture, $"Only {statistics.Frames} batches completed within the time limit: too few for stable statistics on this renderer."));
        }

        var (status, message) = Validate(before, after);
        return new GpuMeasurement
        {
            Values = values,
            Validation = status,
            ValidationMessage = message,
            Parameters = workload.Parameters,
            Info = info,
            Metrics = metrics,
            Warnings = warnings,
        };
    }

    /// <summary>One step from the initial state, finished and checked (untimed).</summary>
    private static ComputeCheck CheckedStep(GpuDevice device, IGpuComputeWorkload workload)
    {
        workload.Reset();
        workload.Step();
        FrameLoop.Finish(device.Gl);
        device.CheckError("Running the validation step");
        return workload.Validate();
    }

    private static (ValidationStatus Status, string Message) Validate(ComputeCheck before, ComputeCheck after)
    {
        if (before.Status == ValidationStatus.Failed)
        {
            return (ValidationStatus.Failed, before.Message);
        }

        if (after.Status == ValidationStatus.Failed)
        {
            return (ValidationStatus.Failed, $"After the measurement: {after.Message}");
        }

        if (!string.Equals(before.Hash, after.Hash, StringComparison.Ordinal))
        {
            return (ValidationStatus.Failed,
                $"The same step from the same data gave different results before and after the measurement ({before.Hash} then {after.Hash}): possible instability or driver fault.");
        }

        return (before.Status, $"{before.Message} Identical result before and after the measurement.");
    }
}
