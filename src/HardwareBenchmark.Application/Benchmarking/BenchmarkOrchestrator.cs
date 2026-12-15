using System.Diagnostics;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Application.Devices;
using HardwareBenchmark.Application.Monitoring;
using HardwareBenchmark.Application.Reports;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Hardware;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.Domain.Scoring;
using HardwareBenchmark.Engine.Abstractions;
using HardwareBenchmark.Engine.Runtime;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace HardwareBenchmark.Application.Benchmarking;

/// <summary>
/// Runs a benchmark suite: captures the hardware and the execution conditions, runs the tests one at a time off the
/// caller's thread (CPU, GPU, memory, storage), reports progress with an ETA, honours cancellation, samples a reduced
/// set of sensors, scores the results with the versioned scoring model and seals the run with an integrity hash.
/// </summary>
public sealed class BenchmarkOrchestrator
{
    public const string SuiteVersion = "HB-SUITE-1";
    private static readonly BenchmarkCategory[] CategoryOrder = [BenchmarkCategory.Cpu, BenchmarkCategory.Gpu, BenchmarkCategory.Memory, BenchmarkCategory.Storage];
    private static readonly TimeSpan ProgressThrottle = TimeSpan.FromMilliseconds(100);

    private readonly IHardwareInfoProvider _hardware;
    private readonly MonitoringService _monitoring;
    private readonly IReadOnlyList<ITestPlanSource> _sources;
    private readonly ExecutionGate _gate;
    private readonly ScoringModel _scoring;
    private readonly ILogger _logger;

    public BenchmarkOrchestrator(
        IHardwareInfoProvider hardware,
        MonitoringService monitoring,
        IEnumerable<ITestPlanSource> sources,
        ExecutionGate gate,
        ScoringModel? scoring = null,
        ILogger<BenchmarkOrchestrator>? logger = null)
    {
        _hardware = hardware ?? throw new ArgumentNullException(nameof(hardware));
        _monitoring = monitoring ?? throw new ArgumentNullException(nameof(monitoring));
        _sources = (sources ?? throw new ArgumentNullException(nameof(sources))).ToList();
        _gate = gate ?? throw new ArgumentNullException(nameof(gate));
        _scoring = scoring ?? ScoringModel.Default;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    public ScoringModel Scoring => _scoring;

    /// <summary>Categories that have a test source in this build (GPU needs the graphics engine).</summary>
    public IReadOnlyList<BenchmarkCategory> AvailableCategories => CategoryOrder.Where(c => _sources.Any(s => s.Category == c)).ToList();

    /// <summary>Lists the tests of a request with their availability on this device, without running anything.</summary>
    public IReadOnlyList<(TestDefinition Definition, TestAvailability Availability)> DescribePlan(BenchmarkRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var environment = DetectEnvironment();
        var profile = ExecutionProfile.For(request.Mode);
        var list = new List<(TestDefinition, TestAvailability)>();
        foreach (var category in CategoryOrder.Where(request.Categories.Contains))
        {
            foreach (var source in _sources.Where(s => s.Category == category))
            {
                using var plan = source.CreatePlan(profile, environment, new TestPlanOptions { Storage = request.Storage, Gpu = request.Gpu });
                list.AddRange(plan.Tests.Where(t => Selected(request, t.Definition)).Select(t => (t.Definition, t.CheckAvailability(environment))));
            }
        }

        return list;
    }

    public Task<BenchmarkRun> RunAsync(BenchmarkRequest request, IProgress<BenchmarkProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Categories.Count == 0)
        {
            throw new ArgumentException("At least one category is required.", nameof(request));
        }

        var gate = _gate.Enter("the benchmark");

        // Everything (including the hardware capture, which can take seconds) runs off the caller's thread.
        return Task.Run(async () =>
        {
            using (gate)
            {
                return await RunCoreAsync(request, progress, cancellationToken).ConfigureAwait(false);
            }
        }, CancellationToken.None);
    }

    private async Task<BenchmarkRun> RunCoreAsync(BenchmarkRequest request, IProgress<BenchmarkProgress>? progress, CancellationToken cancellationToken)
    {
        var startedAt = DateTimeOffset.UtcNow;
        var clock = Stopwatch.StartNew();
        var runWarnings = new List<string>();
        var categories = CategoryOrder.Where(request.Categories.Contains).ToList();
        var profile = ExecutionProfile.For(request.Mode);
        _logger.LogInformation("Benchmark started: {Categories}, mode {Mode}", string.Join(", ", categories), request.Mode);

        progress?.Report(new BenchmarkProgress { Phase = BenchmarkPhase.Preparing, Message = "Reading hardware information", Elapsed = clock.Elapsed });
        var hardware = CaptureHardware(runWarnings, cancellationToken);
        var environment = DetectEnvironment();

        TelemetryRecorder? telemetry = null;
        var results = new List<TestResult>();
        var planOrder = new Dictionary<string, int>(StringComparer.Ordinal);
        var plans = new List<TestPlan>();
        var cancelled = false;
        ExecutionConditions? conditions = null;
        try
        {
            if (request.CollectTelemetry)
            {
                progress?.Report(new BenchmarkProgress { Phase = BenchmarkPhase.Preparing, Message = "Measuring background load", Elapsed = clock.Elapsed });
                telemetry = await StartTelemetryAsync(request.TelemetryInterval, cancellationToken).ConfigureAwait(false);
            }

            conditions = RunConditions.Capture(
                hardware,
                SafeRead(_hardware.ReadPowerState, new PowerInfo()),
                telemetry?.LatestValue(SensorKind.CpuTemperature),
                telemetry?.LatestValue(SensorKind.CpuUsage),
                telemetry?.Interval,
                request.PinThreads);
            conditions.Warnings.AddRange(runWarnings);

            var runnable = new List<(IBenchmarkTest Test, TimeSpan Estimate)>();
            foreach (var category in categories)
            {
                var source = _sources.FirstOrDefault(s => s.Category == category);
                if (source is null)
                {
                    conditions.Warnings.Add($"{category} tests are not available in this build of the application.");
                    continue;
                }

                TestPlan plan;
                try
                {
                    plan = source.CreatePlan(profile, environment, new TestPlanOptions { Storage = request.Storage, Gpu = request.Gpu, Log = Log });
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "Could not prepare the {Category} tests", category);
                    conditions.Warnings.Add($"{category} tests could not be prepared: {ex.Message}");
                    continue;
                }

                plans.Add(plan);
                conditions.Warnings.AddRange(plan.Warnings);
                if (plan.TargetPath is { } target && category == BenchmarkCategory.Storage)
                {
                    conditions.StorageTarget = SafeRead(() => _hardware.ResolveStorageDevice(target), null);
                }

                foreach (var test in plan.Tests.Where(t => Selected(request, t.Definition)))
                {
                    planOrder.TryAdd(test.Definition.Id, planOrder.Count);
                    var availability = test.CheckAvailability(environment);
                    if (availability.IsSupported)
                    {
                        runnable.Add((test, test.EstimateDuration(profile, environment)));
                    }
                    else
                    {
                        results.Add(TestResult.NotExecuted(test.Definition, TestOutcome.Unsupported, availability.Reason));
                    }
                }
            }

            cancelled = await RunTestsAsync(runnable, profile, environment, request, results, progress, clock, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            cancelled = true;
            conditions ??= RunConditions.Capture(hardware, SafeRead(_hardware.ReadPowerState, new PowerInfo()), null, null, null, request.PinThreads);
            conditions.Warnings.AddRange(runWarnings.Except(conditions.Warnings));
        }
        finally
        {
            foreach (var plan in plans)
            {
                try
                {
                    plan.Dispose();
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Cleanup of the {Category} tests failed", plan.Category);
                }
            }
        }

        // Unsupported tests are recorded while the plans are built, the others when they run or are cancelled: list
        // every test in plan order (stable sort), so that the reports do not start with the unsupported ones.
        results = [.. results.OrderBy(r => planOrder.GetValueOrDefault(r.TestId, int.MaxValue))];

        progress?.Report(new BenchmarkProgress { Phase = BenchmarkPhase.Finishing, Message = "Computing scores", OverallFraction = 1, Elapsed = clock.Elapsed });
        conditions.PowerAtEnd = SafeRead(_hardware.ReadPowerState, null);
        conditions.CpuTemperatureAtEndC = telemetry?.LatestValue(SensorKind.CpuTemperature);
        var trace = telemetry?.ToTrace();
        telemetry?.Dispose();

        var scores = _scoring.ComputeScores(results, request.Mode, categories);
        var run = new BenchmarkRun
        {
            Kind = RunKind.Benchmark,
            StartedAt = startedAt,
            FinishedAt = DateTimeOffset.UtcNow,
            Mode = request.Mode,
            Categories = categories,
            SuiteVersion = SuiteVersion,
            ScoringModelVersion = _scoring.Version,
            AppVersion = RuntimeInfo.AppVersion,
            Status = DetermineStatus(cancelled, results, conditions, categories),
            Device = DeviceIdentityFactory.Create(hardware),
            Hardware = hardware,
            Conditions = conditions,
            Tests = results,
            Scores = scores,
            Telemetry = trace,
            Notes = request.Notes,
        };
        if (!_scoring.References.IsCalibrated)
        {
            run.StatusMessage = "The scoring reference set is not calibrated: results are measured but not scored.";
        }

        run = RunPrivacy.RemoveUserPaths(run);
        run.IntegrityHash = ReportSerializer.ComputeIntegrityHash(run);
        _logger.LogInformation("Benchmark finished: {Status}, {Tests} tests, {Duration}", run.Status, results.Count, run.Duration);
        progress?.Report(new BenchmarkProgress { Phase = BenchmarkPhase.Completed, OverallFraction = 1, Elapsed = clock.Elapsed, EstimatedRemaining = TimeSpan.Zero });
        return run;
    }

    private async Task<bool> RunTestsAsync(
        List<(IBenchmarkTest Test, TimeSpan Estimate)> runnable,
        ExecutionProfile profile,
        EngineEnvironment environment,
        BenchmarkRequest request,
        List<TestResult> results,
        IProgress<BenchmarkProgress>? progress,
        Stopwatch clock,
        CancellationToken cancellationToken)
    {
        var totalEstimate = runnable.Sum(r => r.Estimate.TotalSeconds);
        double doneEstimate = 0, doneActual = 0;
        var threads = Math.Clamp(request.Threads ?? environment.LogicalProcessors, 1, Math.Max(1, environment.LogicalProcessors));
        for (var i = 0; i < runnable.Count; i++)
        {
            var (test, estimate) = runnable[i];
            var definition = test.Definition;
            if (cancellationToken.IsCancellationRequested)
            {
                MarkCancelled(runnable.Skip(i), results);
                return true;
            }

            var index = i;
            var lastReport = 0L;
            var testClock = Stopwatch.StartNew();
            BenchmarkProgress Snapshot(double fraction)
            {
                fraction = Math.Clamp(fraction, 0, 1);
                var overall = totalEstimate > 0 ? (doneEstimate + (fraction * estimate.TotalSeconds)) / totalEstimate : 0;
                var pace = doneEstimate > 0 ? Math.Clamp(doneActual / doneEstimate, 0.5, 4) : 1;
                var remaining = Math.Max(0, totalEstimate - doneEstimate - (fraction * estimate.TotalSeconds)) * pace;
                return new BenchmarkProgress
                {
                    Phase = BenchmarkPhase.Running,
                    CurrentTestId = definition.Id,
                    CurrentTestName = definition.Name,
                    CurrentCategory = definition.Category,
                    TestIndex = index + 1,
                    TestCount = runnable.Count,
                    TestFraction = fraction,
                    OverallFraction = overall,
                    Elapsed = clock.Elapsed,
                    EstimatedRemaining = TimeSpan.FromSeconds(remaining),
                };
            }

            progress?.Report(Snapshot(0));
            var testProgress = progress is null ? null : new InlineProgress<double>(fraction =>
            {
                var now = Stopwatch.GetTimestamp();
                if (Stopwatch.GetElapsedTime(Interlocked.Read(ref lastReport), now) >= ProgressThrottle)
                {
                    Interlocked.Exchange(ref lastReport, now);
                    progress.Report(Snapshot(fraction));
                }
            });

            var context = new TestExecutionContext
            {
                Profile = profile,
                Environment = environment,
                ThreadCount = threads,
                PinThreads = request.PinThreads,
                Progress = testProgress,
                CancellationToken = cancellationToken,
                Storage = request.Storage,
                Gpu = request.Gpu,
                Log = Log,
            };

            TestResult result;
            try
            {
                _logger.LogInformation("Running {Test}", definition.VersionedId);
                result = await test.RunAsync(context).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                MarkCancelled(runnable.Skip(i), results);
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Test {Test} failed", definition.VersionedId);
                result = TestResult.NotExecuted(definition, TestOutcome.Failed, FailureMessage(ex));
            }

            results.Add(result);

            // Taken before the totals include this test: Snapshot(1) already adds the whole of its estimate.
            var completed = Snapshot(1) with { CompletedTest = result };
            doneEstimate += estimate.TotalSeconds;
            doneActual += testClock.Elapsed.TotalSeconds;
            progress?.Report(completed);
        }

        return false;
    }

    /// <summary>
    /// The exception's message, with its type when the message alone says little: trimmed mobile builds keep only the
    /// resource key ("Arg_PlatformNotSupported") instead of the text.
    /// </summary>
    internal static string FailureMessage(Exception ex)
    {
        var message = ex.Message;
        var type = ex.GetType().Name;
        return string.IsNullOrWhiteSpace(message) || !message.Contains(' ', StringComparison.Ordinal) ? $"{type}: {message}".TrimEnd(' ', ':') : message;
    }

    private static void MarkCancelled(IEnumerable<(IBenchmarkTest Test, TimeSpan Estimate)> remaining, List<TestResult> results) =>
        results.AddRange(remaining.Select(r => TestResult.NotExecuted(r.Test.Definition, TestOutcome.Cancelled, "The run was cancelled.")));

    private static RunStatus DetermineStatus(bool cancelled, List<TestResult> results, ExecutionConditions conditions, List<BenchmarkCategory> categories)
    {
        if (cancelled)
        {
            return RunStatus.Cancelled;
        }

        var completed = results.Count(r => r.Outcome == TestOutcome.Completed);
        if (completed == 0)
        {
            return RunStatus.Failed;
        }

        var missingCategory = categories.Any(c => !results.Any(r => r.Category == c && r.Outcome == TestOutcome.Completed));
        return results.Any(r => r.Outcome == TestOutcome.Failed) || missingCategory ? RunStatus.Partial : RunStatus.Completed;
    }

    private static bool Selected(BenchmarkRequest request, TestDefinition definition) =>
        request.TestFilter is not { Count: > 0 } filter || filter.Any(prefix => definition.Id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    private EngineEnvironment DetectEnvironment()
    {
        var memory = SafeRead(_hardware.ReadMemory, new MemoryInfo());
        var caches = SafeRead(_hardware.ReadCacheSizes, new CacheSizes());
        return EngineEnvironment.Detect(memory.AvailableBytes, caches);
    }

    private HardwareSnapshot CaptureHardware(List<string> warnings, CancellationToken cancellationToken)
    {
        try
        {
            return _hardware.Capture(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Hardware capture failed");
            warnings.Add($"Hardware information could not be read: {ex.Message}");
            return new HardwareSnapshot();
        }
    }

    private async Task<TelemetryRecorder?> StartTelemetryAsync(TimeSpan interval, CancellationToken cancellationToken)
    {
        try
        {
            var recorder = await TelemetryRecorder.StartAsync(_monitoring, interval, s => TelemetryRecorder.BenchmarkKinds.Contains(s.Kind), cancellationToken).ConfigureAwait(false);

            // Usage sensors need two samples; the second one gives the background load right before the run.
            await recorder.WaitForFramesAsync(2, interval * 3, cancellationToken).ConfigureAwait(false);
            return recorder;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Telemetry could not be started");
            return null;
        }
    }

    private T SafeRead<T>(Func<T> read, T fallback)
    {
        try
        {
            return read();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Platform query failed");
            return fallback;
        }
    }

    private void Log(string message) => _logger.LogInformation("{Message}", message);

    /// <summary>Progress that runs the callback synchronously (no SynchronizationContext capture on worker threads).</summary>
    private sealed class InlineProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
