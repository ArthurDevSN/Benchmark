using System.Diagnostics;
using System.Globalization;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Application.Benchmarking;
using HardwareBenchmark.Application.Devices;
using HardwareBenchmark.Application.Monitoring;
using HardwareBenchmark.Application.Reports;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Hardware;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.Engine.Abstractions;
using HardwareBenchmark.Engine.Runtime;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace HardwareBenchmark.Application.Stress;

/// <summary>Runs stress tests under the <see cref="StressSafetyPolicy"/>.</summary>
public sealed class StressTestService
{
    private readonly IHardwareInfoProvider _hardware;
    private readonly MonitoringService _monitoring;
    private readonly IReadOnlyList<IStressWorkloadSource> _sources;
    private readonly ExecutionGate _gate;
    private readonly ILogger _logger;

    public StressTestService(
        IHardwareInfoProvider hardware,
        MonitoringService monitoring,
        IEnumerable<IStressWorkloadSource> sources,
        ExecutionGate gate,
        ILogger<StressTestService>? logger = null)
    {
        _hardware = hardware ?? throw new ArgumentNullException(nameof(hardware));
        _monitoring = monitoring ?? throw new ArgumentNullException(nameof(monitoring));
        _sources = (sources ?? throw new ArgumentNullException(nameof(sources))).ToList();
        _gate = gate ?? throw new ArgumentNullException(nameof(gate));
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    /// <summary>Checks a request against the safety policy without starting anything.</summary>
    public async Task<StressPreflight> EvaluateAsync(StressTestRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        await _monitoring.InitializeAsync(cancellationToken).ConfigureAwait(false);
        var environment = DetectEnvironment();
        var options = new StressWorkloadOptions { MemoryBytes = request.MemoryBytes, Gpu = request.Gpu };
        var workloads = _sources.ToDictionary(s => s.Component, s => s.CheckAvailability(environment, options));
        return StressSafetyPolicy.Evaluate(request, _monitoring.Sensors, Safe(_hardware.ReadPowerState, new PowerInfo()), Safe(_hardware.ReadBattery, null), environment, workloads);
    }

    /// <summary>Starts a test. Throws <see cref="StressTestRejectedException"/> when the safety policy refuses it.</summary>
    public async Task<StressTestSession> StartAsync(StressTestRequest request, IProgress<StressProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        var preflight = await EvaluateAsync(request, cancellationToken).ConfigureAwait(false);
        if (!preflight.Allowed)
        {
            throw new StressTestRejectedException(preflight.Reason?.Text ?? "The stress test is not allowed on this device.");
        }

        var gate = _gate.Enter("the stress test");
        var session = new StressTestSession();
        session.Attach(Task.Run(async () =>
        {
            using (gate)
            {
                return await RunAsync(request, preflight, session, progress).ConfigureAwait(false);
            }
        }, CancellationToken.None));
        return session;
    }

    private async Task<BenchmarkRun> RunAsync(StressTestRequest request, StressPreflight preflight, StressTestSession session, IProgress<StressProgress>? progress)
    {
        var startedAt = DateTimeOffset.UtcNow;
        var hardware = Safe(() => _hardware.Capture(), new HardwareSnapshot());
        var environment = DetectEnvironment();
        var power = Safe(_hardware.ReadPowerState, new PowerInfo());
        var limits = preflight.Limits;
        _logger.LogInformation("Stress test started: {Kind}, {Duration}", request.Kind, request.Duration);

        using var telemetry = await TelemetryRecorder.StartAsync(_monitoring, request.SampleInterval, s => TelemetryRecorder.BenchmarkKinds.Contains(s.Kind), CancellationToken.None).ConfigureAwait(false);
        var conditions = RunConditions.Capture(hardware, power, telemetry.LatestValue(SensorKind.CpuTemperature), null, telemetry.Interval, pinThreads: false);
        conditions.Warnings.AddRange(preflight.Warnings.Select(w => w.Text));

        using var stop = new CancellationTokenSource();
        var workloads = CreateWorkloads(request, environment, conditions.Warnings);
        var monitor = new StressMonitor(this, request, limits, workloads, telemetry, session, progress, environment.IsMobile);
        var outcome = new StressTestOutcome
        {
            Kind = request.Kind,
            RequestedDuration = request.Duration,
            IntensityPercent = Math.Round(100.0 * workloads.Where(w => w.Component == StressComponent.Cpu).Sum(w => w.Threads) / Math.Max(1, environment.LogicalProcessors), 1),
            SafetyLimits = [.. limits.Describe()],
        };

        var clock = Stopwatch.StartNew();
        var started = new List<IStressWorkload>();
        try
        {
            foreach (var workload in workloads)
            {
                // Start returns once the worker threads have allocated their data and are running.
                workload.Start(stop.Token);
                started.Add(workload);
                conditions.Warnings.AddRange(workload.Warnings.Except(conditions.Warnings));
            }

            clock.Restart();
            monitor.Begin();
            var faults = Task.WhenAny(started.Select(w => w.Completion));
            var deadline = Task.Delay(request.Duration, session.StopToken);
            await Task.WhenAny(deadline, faults, monitor.SafetyStop).ConfigureAwait(false);
            if (faults.IsCompleted && (await faults.ConfigureAwait(false)).Exception is { } fault)
            {
                monitor.Abort($"The workload failed: {fault.GetBaseException().Message}");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Stress workload could not start");
            monitor.Abort($"The workload could not start: {ex.Message}");
        }
        finally
        {
            stop.Cancel();
            monitor.End();
            foreach (var workload in started)
            {
                try
                {
                    await workload.Completion.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Stress workload {Name} ended with an error", workload.Name);
                }
            }

            foreach (var workload in workloads)
            {
                workload.Dispose();
            }
        }

        outcome.ActualDuration = clock.Elapsed;
        monitor.Complete(outcome, session);
        conditions.PowerAtEnd = Safe(_hardware.ReadPowerState, null);
        conditions.CpuTemperatureAtEndC = telemetry.LatestValue(SensorKind.CpuTemperature);

        var run = new BenchmarkRun
        {
            Kind = RunKind.StressTest,
            StartedAt = startedAt,
            FinishedAt = DateTimeOffset.UtcNow,
            Mode = BenchmarkMode.Standard,
            Categories = workloads.Select(w => Category(w.Component)).Distinct().ToList(),
            SuiteVersion = BenchmarkOrchestrator.SuiteVersion,
            AppVersion = RuntimeInfo.AppVersion,
            Status = outcome.Verdict switch
            {
                StressVerdict.Cancelled => RunStatus.Cancelled,
                StressVerdict.AbortedBySafety => RunStatus.Partial,
                _ => RunStatus.Completed,
            },
            StatusMessage = outcome.AbortReason,
            Device = DeviceIdentityFactory.Create(hardware),
            Hardware = hardware,
            Conditions = conditions,
            Telemetry = telemetry.ToTrace(),
            Stress = outcome,
        };
        run = RunPrivacy.RemoveUserPaths(run);
        run.IntegrityHash = ReportSerializer.ComputeIntegrityHash(run);
        _logger.LogInformation("Stress test finished: {Verdict} after {Duration}", outcome.Verdict, outcome.ActualDuration);
        return run;
    }

    private List<IStressWorkload> CreateWorkloads(StressTestRequest request, EngineEnvironment environment, List<string> warnings)
    {
        var threads = Math.Clamp(request.Threads ?? environment.LogicalProcessors, 1, environment.LogicalProcessors);
        var list = new List<IStressWorkload>();
        IStressWorkloadSource? Source(StressComponent component, StressWorkloadOptions options) => _sources.FirstOrDefault(s => s.Component == component && s.CheckAvailability(environment, options).IsSupported);
        void Add(StressComponent component, StressWorkloadOptions options)
        {
            if (Source(component, options) is { } source)
            {
                list.Add(source.Create(options, environment));
            }
        }

        var log = (Action<string>)(message => _logger.LogInformation("{Message}", message));
        switch (request.Kind)
        {
            case StressTestKind.Cpu:
                Add(StressComponent.Cpu, new StressWorkloadOptions { Threads = threads, Log = log });
                break;
            case StressTestKind.Memory:
                Add(StressComponent.Memory, new StressWorkloadOptions { Threads = threads, MemoryBytes = request.MemoryBytes, Log = log });
                break;
            case StressTestKind.Gpu:
                Add(StressComponent.Gpu, new StressWorkloadOptions { Threads = 1, Gpu = request.Gpu, Log = log });
                break;
            case StressTestKind.Combined:
                var memoryThreads = Math.Max(1, threads / 4);
                var cpuThreads = Math.Max(1, threads - memoryThreads);
                Add(StressComponent.Gpu, new StressWorkloadOptions { Threads = 1, Gpu = request.Gpu, Log = log });
                Add(StressComponent.Cpu, new StressWorkloadOptions { Threads = cpuThreads, Log = log });
                Add(StressComponent.Memory, new StressWorkloadOptions { Threads = memoryThreads, MemoryBytes = request.MemoryBytes, Log = log });
                if (list.All(w => w.Component != StressComponent.Gpu))
                {
                    warnings.Add("The combined test runs without the GPU workload.");
                }

                break;
        }

        if (list.Count == 0)
        {
            throw new StressTestRejectedException("No stress workload is available for this test on this device.");
        }

        return list;
    }

    private static BenchmarkCategory Category(StressComponent component) => component switch
    {
        StressComponent.Cpu => BenchmarkCategory.Cpu,
        StressComponent.Memory => BenchmarkCategory.Memory,
        _ => BenchmarkCategory.Gpu,
    };

    internal PowerInfo ReadPower() => Safe(_hardware.ReadPowerState, new PowerInfo());

    internal BatteryInfo? ReadBattery() => Safe(_hardware.ReadBattery, null);

    internal MemoryInfo ReadMemory() => Safe(_hardware.ReadMemory, new MemoryInfo());

    internal ILogger Logger => _logger;

    private EngineEnvironment DetectEnvironment() =>
        EngineEnvironment.Detect(Safe(_hardware.ReadMemory, new MemoryInfo()).AvailableBytes, Safe(_hardware.ReadCacheSizes, new CacheSizes()));

    private T Safe<T>(Func<T> read, T fallback)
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

    internal static string Format(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Handle of a running stress test.</summary>
public sealed class StressTestSession
{
    private readonly CancellationTokenSource _stop = new();
    private Task<BenchmarkRun>? _completion;

    public Task<BenchmarkRun> Completion => _completion ?? throw new InvalidOperationException("The session has not started.");

    public StressStopReason? StopReason { get; private set; }

    public string? StopMessage { get; private set; }

    internal CancellationToken StopToken => _stop.Token;

    /// <summary>Stops the test immediately. The result keeps everything measured until now.</summary>
    public void Stop(StressStopReason reason, string? message = null)
    {
        if (StopReason is null)
        {
            StopReason = reason;
            StopMessage = message;
        }

        _stop.Cancel();
    }

    internal void Attach(Task<BenchmarkRun> completion) => _completion = completion;
}
