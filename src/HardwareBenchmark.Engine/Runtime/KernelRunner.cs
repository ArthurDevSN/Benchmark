using System.Diagnostics;
using System.Runtime;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Engine.Abstractions;

namespace HardwareBenchmark.Engine.Runtime;

/// <summary>Raw output of <see cref="KernelRunner.Measure"/>.</summary>
public sealed class KernelMeasurement
{
    public required IReadOnlyList<double> IterationValues { get; init; }
    public required int Repetitions { get; init; }
    public required double SecondsPerRepetition { get; init; }
    public required KernelValidation Validation { get; init; }
    public required int Threads { get; init; }
    public required int PinnedThreads { get; init; }
    public required TimeSpan WarmUp { get; init; }
    public required TimeSpan Preparation { get; init; }
    public int GcCollectionsDuringMeasurement { get; init; }
    public List<string> Warnings { get; init; } = [];
}

/// <summary>
/// The measurement loop shared by every compute kernel:
/// prepare (untimed, on the workers for first-touch locality) → full GC → warm-up → calibrate repetitions →
/// N timed iterations → validation (untimed).
/// </summary>
public static class KernelRunner
{
    public static KernelMeasurement Measure(
        KernelSpec spec,
        int threads,
        ExecutionProfile profile,
        bool pinThreads,
        IProgress<double>? progress,
        Action<string>? log,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentOutOfRangeException.ThrowIfLessThan(threads, 1);

        var shared = spec.Parallelism == ParallelismModel.SharedWork;
        var workerCount = shared ? 1 : threads;
        var kernels = new IComputeKernel[workerCount];
        var warnings = new List<string>();
        var previousLatency = TryGetLatencyMode();
        var latencyChanged = false;

        using var group = new WorkerGroup(workerCount, pinThreads && !shared, log);
        try
        {
            var prepareWatch = Stopwatch.StartNew();
            group.Run(w =>
            {
                kernels[w] = spec.Factory(new KernelCreationContext(w, workerCount, threads) { CancellationToken = cancellationToken });
                return 0;
            });
            prepareWatch.Stop();

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            latencyChanged = TrySetLatencyMode(GCLatencyMode.SustainedLowLatency);
            if (!latencyChanged)
            {
                log?.Invoke("The runtime does not support GC latency modes: measuring with its default mode.");
            }

            cancellationToken.ThrowIfCancellationRequested();

            // Warm-up with single repetitions. Also establishes the determinism reference of each kernel.
            var validation = KernelValidation.NotRun;
            var warmWatch = Stopwatch.StartNew();
            var warmRuns = 0;
            long lastTicks;
            do
            {
                lastTicks = group.Run(w => kernels[w].Execute(1, cancellationToken));
                validation = KernelValidation.Combine(validation, ValidateWorkers(kernels, group.Results, 1));
                warmRuns++;
                progress?.Report(Math.Min(0.2, 0.2 * warmWatch.Elapsed.TotalSeconds / Math.Max(1e-3, profile.WarmUp.TotalSeconds)));
            }
            while ((warmWatch.Elapsed < profile.WarmUp || warmRuns < 2) && warmRuns < 100_000);

            warmWatch.Stop();
            var secondsPerRep = Math.Max(lastTicks / (double)Stopwatch.Frequency, 1e-7);
            var repetitions = (int)Math.Clamp(Math.Ceiling(profile.TargetIterationTime.TotalSeconds / secondsPerRep), 1, 10_000_000);

            var values = new List<double>(profile.Iterations);
            var gcBefore = GC.CollectionCount(0) + GC.CollectionCount(1) + GC.CollectionCount(2);
            var workPerIteration = kernels.Sum(k => k.WorkPerRepetition) * repetitions;
            for (var i = 0; i < profile.Iterations; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var ticks = group.Run(w => kernels[w].Execute(repetitions, cancellationToken));
                var seconds = ticks / (double)Stopwatch.Frequency;
                values.Add(spec.TimePerUnitScale is { } scale ? seconds / workPerIteration * scale : workPerIteration / seconds / spec.UnitDivisor);
                validation = KernelValidation.Combine(validation, ValidateWorkers(kernels, group.Results, repetitions));
                progress?.Report(0.2 + (0.8 * (i + 1) / profile.Iterations));
            }

            var gcDuring = GC.CollectionCount(0) + GC.CollectionCount(1) + GC.CollectionCount(2) - gcBefore;
            if (gcDuring > 0 && !spec.AllocatesByDesign)
            {
                warnings.Add($"{gcDuring} garbage collection(s) occurred during the measured iterations.");
            }

            foreach (var kernel in kernels)
            {
                validation = KernelValidation.Combine(validation, kernel.ValidateOutput());
            }

            if (validation.Status == ValidationStatus.Failed)
            {
                log?.Invoke($"Validation failed: {validation.Message}");
            }

            return new KernelMeasurement
            {
                IterationValues = values,
                Repetitions = repetitions,
                SecondsPerRepetition = secondsPerRep,
                Validation = validation,
                Threads = threads,
                PinnedThreads = group.PinnedThreads,
                WarmUp = warmWatch.Elapsed,
                Preparation = prepareWatch.Elapsed,
                GcCollectionsDuringMeasurement = gcDuring,
                Warnings = warnings,
            };
        }
        finally
        {
            if (latencyChanged && previousLatency is { } previous)
            {
                TrySetLatencyMode(previous);
            }

            foreach (var kernel in kernels)
            {
                kernel?.Dispose();
            }
        }
    }

    /// <summary>
    /// Sets the GC latency mode where the runtime allows it. Mono (Android, iOS) does not: its setter throws
    /// <see cref="PlatformNotSupportedException"/>, which made every CPU test fail there before it started.
    /// </summary>
    internal static bool TrySetLatencyMode(GCLatencyMode mode, Action<GCLatencyMode>? set = null)
    {
        try
        {
            (set ?? (m => GCSettings.LatencyMode = m))(mode);
            return true;
        }
        catch (Exception ex) when (ex is PlatformNotSupportedException or NotSupportedException or InvalidOperationException)
        {
            return false;
        }
    }

    private static GCLatencyMode? TryGetLatencyMode()
    {
        try
        {
            return GCSettings.LatencyMode;
        }
        catch (Exception ex) when (ex is PlatformNotSupportedException or NotSupportedException)
        {
            return null;
        }
    }

    private static KernelValidation ValidateWorkers(IComputeKernel[] kernels, IReadOnlyList<ulong> results, int repetitions)
    {
        var validation = KernelValidation.NotRun;
        for (var w = 0; w < kernels.Length; w++)
        {
            validation = KernelValidation.Combine(validation, kernels[w].ValidateChecksum(results[w], repetitions));
        }

        // Every worker performs the same work on identical input: results must agree.
        for (var w = 1; w < kernels.Length; w++)
        {
            if (results[w] != results[0])
            {
                return KernelValidation.Failed($"Worker {w} produced a different result than worker 0 (possible core instability).");
            }
        }

        return validation;
    }
}
