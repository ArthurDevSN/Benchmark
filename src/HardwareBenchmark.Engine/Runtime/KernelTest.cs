using System.Diagnostics;
using System.Globalization;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.Domain.Statistics;
using HardwareBenchmark.Engine.Abstractions;

namespace HardwareBenchmark.Engine.Runtime;

/// <summary><see cref="IBenchmarkTest"/> backed by a compute kernel measured with <see cref="KernelRunner"/>.</summary>
public sealed class KernelTest : IBenchmarkTest
{
    private readonly KernelSpec _spec;
    private readonly Func<EngineEnvironment, TestAvailability>? _availability;
    private readonly double _nominalSecondsPerRepetition;

    public KernelTest(TestDefinition definition, KernelSpec spec, Func<EngineEnvironment, TestAvailability>? availability = null, double nominalSecondsPerRepetition = 0.005)
    {
        Definition = definition ?? throw new ArgumentNullException(nameof(definition));
        _spec = spec ?? throw new ArgumentNullException(nameof(spec));
        _availability = availability;
        _nominalSecondsPerRepetition = nominalSecondsPerRepetition;
    }

    public TestDefinition Definition { get; }

    public TestAvailability CheckAvailability(EngineEnvironment environment) =>
        _availability?.Invoke(environment) ?? TestAvailability.Supported;

    public TimeSpan EstimateDuration(ExecutionProfile profile, EngineEnvironment environment) =>
        profile.WarmUp
        + (profile.TargetIterationTime * profile.Iterations)
        + TimeSpan.FromSeconds(_nominalSecondsPerRepetition * 4);

    public Task<TestResult> RunAsync(TestExecutionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Task.Factory.StartNew(
            () => Run(context),
            context.CancellationToken,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);
    }

    private TestResult Run(TestExecutionContext context)
    {
        var watch = Stopwatch.StartNew();
        var threads = Definition.Threading == ThreadingMode.SingleThread ? 1 : Math.Max(1, context.ThreadCount);
        var measurement = KernelRunner.Measure(_spec, threads, context.Profile, context.PinThreads, context.Progress, context.Log, context.CancellationToken);
        var statistics = SampleStatistics.Compute(measurement.IterationValues);
        var warnings = new List<string>(_spec.Warnings);
        warnings.AddRange(measurement.Warnings);
        if (!statistics.IsConsistent(context.Profile.MaxCoefficientOfVariation))
        {
            warnings.Add(string.Create(CultureInfo.InvariantCulture, $"Inconsistent result: coefficient of variation {statistics.CoefficientOfVariation:P1} exceeds {context.Profile.MaxCoefficientOfVariation:P0}."));
        }

        if (statistics.OutlierCount > 0)
        {
            warnings.Add($"{statistics.OutlierCount} outlier iteration(s) detected (median is used for scoring).");
        }

        var info = new Dictionary<string, string>
        {
            ["repetitionsPerIteration"] = measurement.Repetitions.ToString(CultureInfo.InvariantCulture),
            ["secondsPerRepetition"] = measurement.SecondsPerRepetition.ToString("G6", CultureInfo.InvariantCulture),
            ["warmUpSeconds"] = measurement.WarmUp.TotalSeconds.ToString("F3", CultureInfo.InvariantCulture),
            ["preparationSeconds"] = measurement.Preparation.TotalSeconds.ToString("F3", CultureInfo.InvariantCulture),
            ["pinnedThreads"] = measurement.PinnedThreads.ToString(CultureInfo.InvariantCulture),
            ["parallelism"] = _spec.Parallelism.ToString(),
            ["gcCollections"] = measurement.GcCollectionsDuringMeasurement.ToString(CultureInfo.InvariantCulture),
        };
        foreach (var pair in _spec.Info)
        {
            info[pair.Key] = pair.Value;
        }

        return new TestResult
        {
            TestId = Definition.Id,
            TestVersion = Definition.Version,
            Category = Definition.Category,
            Name = Definition.Name,
            Unit = Definition.Unit,
            Direction = Definition.Direction,
            Class = Definition.Class,
            Threading = Definition.Threading,
            ScoreKind = Definition.ScoreKind,
            Variant = Definition.Variant,
            Threads = measurement.Threads,
            Samples = measurement.IterationValues,
            Statistics = statistics,
            Validation = measurement.Validation.Status,
            ValidationMessage = measurement.Validation.Message,
            Parameters = _spec.Parameters,
            Info = info,
            Warnings = warnings,
            Duration = watch.Elapsed,
        };
    }
}
