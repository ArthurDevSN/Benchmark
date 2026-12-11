using System.Diagnostics;
using System.Globalization;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.Domain.Statistics;
using HardwareBenchmark.Engine.Abstractions;
using HardwareBenchmark.Engine.Gpu.Context;
using HardwareBenchmark.Engine.Gpu.Rendering;

namespace HardwareBenchmark.Engine.Gpu.Tests;

/// <summary>What one GPU workload measured, before the common labelling turns it into a <see cref="TestResult"/>.</summary>
internal sealed record GpuMeasurement
{
    /// <summary>Per-iteration values of the primary metric.</summary>
    public required IReadOnlyList<double> Values { get; init; }

    public required ValidationStatus Validation { get; init; }
    public required string ValidationMessage { get; init; }

    /// <summary>Workload parameters (part of the comparability key).</summary>
    public IReadOnlyDictionary<string, string> Parameters { get; init; } = new Dictionary<string, string>();

    public IReadOnlyDictionary<string, string> Info { get; init; } = new Dictionary<string, string>();
    public IReadOnlyList<SecondaryMetric> Metrics { get; init; } = [];
    public IReadOnlyList<DataSeries> Series { get; init; } = [];
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

/// <summary>
/// Common part of the GPU tests. Every run opens its own context on a dedicated thread, checks the live driver again
/// (the plan was checked against a probe), measures, and labels the result with the renderer that produced it: the
/// renderer class (hardware, software, virtual) is a workload parameter, so results of different classes are never
/// compared, and software-rendered results never feed a score.
/// </summary>
internal abstract class GpuTest : IBenchmarkTest
{
    private readonly GpuFeature _feature;
    private readonly GpuProbeResult _probe;
    private readonly GpuApi? _api;

    protected GpuTest(TestDefinition definition, GpuFeature feature, GpuTestOptions options, GpuProbeResult probe, GpuApi? api)
    {
        Definition = definition ?? throw new ArgumentNullException(nameof(definition));
        Options = options ?? throw new ArgumentNullException(nameof(options));
        _probe = probe ?? throw new ArgumentNullException(nameof(probe));
        _feature = feature;
        _api = api;
    }

    public TestDefinition Definition { get; }

    protected GpuTestOptions Options { get; }

    /// <summary>Size of the rendered frames, or null for workloads without frames.</summary>
    protected virtual (int Width, int Height)? FrameSize => null;

    /// <summary>Whether this configuration feeds the score of <see cref="TestDefinition.ScoreKind"/>.</summary>
    protected virtual bool IsScoredConfiguration => true;

    /// <summary>Reason recorded when <see cref="IsScoredConfiguration"/> is false.</summary>
    protected virtual string? NotScoredReason => null;

    /// <summary>User options that change the work (preset, resolution...), recorded as parameters.</summary>
    protected virtual IReadOnlyDictionary<string, string> ConfigurationParameters { get; } = new Dictionary<string, string>();

    public TestAvailability CheckAvailability(EngineEnvironment environment) =>
        GpuAvailability.Check(_probe, Options, _feature, FrameSize);

    public TimeSpan EstimateDuration(ExecutionProfile profile, EngineEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.GpuWarmUp + profile.GpuTestDuration + TimeSpan.FromSeconds(1.5);
    }

    public Task<TestResult> RunAsync(TestExecutionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return GpuThread.RunAsync("hb-gpu-test", () => Run(context));
    }

    /// <summary>Runs on the test's GPU thread with the context current.</summary>
    protected abstract GpuMeasurement Measure(GpuDevice device, TestExecutionContext context);

    protected static FrameLoopSettings LoopSettings(ExecutionProfile profile) => new()
    {
        WarmUp = profile.GpuWarmUp,
        Duration = profile.GpuTestDuration,
        MinFrames = profile.Iterations * 3,
    };

    /// <summary>Forwards loop progress in steps of 0.5 % at most (the loop reports after every frame).</summary>
    protected static Action<double> ProgressReporter(IProgress<double>? progress)
    {
        var last = -1.0;
        return value =>
        {
            if (progress is not null && (value - last >= 0.005 || value >= 1))
            {
                last = value;
                progress.Report(value);
            }
        };
    }

    protected static string Format(double value, string format = "G6") => value.ToString(format, CultureInfo.InvariantCulture);

    private TestResult Run(TestExecutionContext context)
    {
        var watch = Stopwatch.StartNew();
        context.CancellationToken.ThrowIfCancellationRequested();
        var diagnostics = new List<string>();
        using var gpu = GpuContextFactory.Create(_api, diagnostics);
        var info = GpuApiInfo.Query(gpu);
        var availability = GpuAvailability.Check(new GpuProbeResult { Info = info }, Options, _feature, FrameSize);
        if (!availability.IsSupported)
        {
            return TestResult.NotExecuted(Definition, TestOutcome.Unsupported, availability.Reason);
        }

        var measurement = Measure(new GpuDevice(gpu.Gl, info), context);
        var statistics = SampleStatistics.Compute(measurement.Values);
        var scored = Definition.ScoreKind is not null && !info.IsSoftware && IsScoredConfiguration;

        var parameters = new Dictionary<string, string>(ConfigurationParameters);
        foreach (var pair in measurement.Parameters)
        {
            parameters[pair.Key] = pair.Value;
        }

        parameters["renderer"] = info.RendererClass.ToString().ToLowerInvariant();

        var warnings = new List<string>();
        switch (info.RendererClass)
        {
            case GpuRendererClass.Software:
                warnings.Add($"Software renderer ({info.Renderer}): measures the CPU, not a GPU; not scored, compared only with other software-rendered results.");
                break;
            case GpuRendererClass.Virtual:
                warnings.Add($"Virtual GPU ({info.Renderer}): includes the virtualization overhead; compared only with other virtual-GPU results.");
                break;
        }

        if (Definition.ScoreKind is not null && !info.IsSoftware && !IsScoredConfiguration && NotScoredReason is { } reason)
        {
            warnings.Add(reason);
        }

        warnings.AddRange(measurement.Warnings);
        if (!statistics.IsConsistent(context.Profile.MaxCoefficientOfVariation))
        {
            warnings.Add(string.Create(CultureInfo.InvariantCulture, $"Inconsistent result: coefficient of variation {statistics.CoefficientOfVariation:P1} exceeds {context.Profile.MaxCoefficientOfVariation:P0}."));
        }

        if (statistics.OutlierCount > 0)
        {
            warnings.Add($"{statistics.OutlierCount} outlier iteration(s) detected (median is used for scoring).");
        }

        var details = new Dictionary<string, string>
        {
            ["api"] = info.VersionLabel,
            ["apiVersion"] = info.Version,
            ["shadingLanguage"] = info.ShadingLanguageVersion,
            ["vendor"] = info.Vendor,
            ["renderer"] = info.Renderer,
            ["rendererClass"] = info.RendererClass.ToString(),
            ["rendererClassReason"] = info.RendererClassReason,
            ["contextPlatform"] = info.Platform,
        };
        if (info.DeviceName is { } device)
        {
            details["device"] = device;
        }

        if (diagnostics.Count > 0)
        {
            details["contextAttempts"] = string.Join(" | ", diagnostics);
        }

        foreach (var pair in measurement.Info)
        {
            details[pair.Key] = pair.Value;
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
            ScoreKind = scored ? Definition.ScoreKind : null,
            Variant = Definition.Variant,
            Threads = 1,
            Samples = measurement.Values,
            Statistics = statistics,
            Validation = measurement.Validation,
            ValidationMessage = measurement.ValidationMessage,
            Parameters = parameters,
            Info = details,
            SecondaryMetrics = measurement.Metrics,
            Series = measurement.Series,
            Warnings = warnings,
            Duration = watch.Elapsed,
        };
    }
}
