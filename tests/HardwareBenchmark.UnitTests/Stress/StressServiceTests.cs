using System.Diagnostics;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Application.Benchmarking;
using HardwareBenchmark.Application.Monitoring;
using HardwareBenchmark.Application.Stress;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Hardware;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.Engine.Abstractions;
using Moq;

namespace HardwareBenchmark.UnitTests.Stress;

/// <summary>
/// Safety behaviour of the stress service with a simulated load and simulated sensors (test doubles only): the
/// service must stop by itself at the temperature limit, stop at once when asked, and report what it observed.
/// </summary>
public sealed class StressServiceTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly FakeSensors _sensors = new();
    private readonly FakeWorkload _workload = new();
    private readonly MonitoringService _monitoring;
    private readonly StressTestService _service;

    public StressServiceTests()
    {
        var hardware = new Mock<IHardwareInfoProvider>();
        hardware.SetupGet(h => h.PlatformName).Returns("Test");
        hardware.Setup(h => h.Capture(It.IsAny<CancellationToken>())).Returns(new HardwareSnapshot());
        hardware.Setup(h => h.ReadPowerState()).Returns(new PowerInfo { Source = PowerSource.Ac, ThermalState = OsThermalState.Nominal });
        hardware.Setup(h => h.ReadMemory()).Returns(new MemoryInfo { TotalBytes = 16L << 30, AvailableBytes = 8L << 30 });
        hardware.Setup(h => h.ReadCacheSizes()).Returns(new CacheSizes());
        hardware.Setup(h => h.ReadBattery()).Returns((BatteryInfo?)null);
        _monitoring = new MonitoringService(() => _sensors);
        _service = new StressTestService(hardware.Object, _monitoring, [new FakeSource(_workload)], new ExecutionGate());
    }

    public void Dispose() => _monitoring.Dispose();

    private static StressTestRequest Request(double seconds = 60) => new()
    {
        Kind = StressTestKind.Cpu,
        Duration = TimeSpan.FromSeconds(seconds),
        SampleInterval = TimeSpan.FromMilliseconds(250),
    };

    [Fact]
    public async Task ReachingTheTemperatureLimit_StopsTheTestBySafety()
    {
        _sensors.CpuTemperature = StressSafetyPolicy.DefaultMaxCpuTemperatureC + 2;

        var session = await _service.StartAsync(Request(), cancellationToken: TestContext.Current.CancellationToken);
        var run = await session.Completion.WaitAsync(Timeout, TestContext.Current.CancellationToken);

        var outcome = run.Stress!;
        Assert.Equal(StressVerdict.AbortedBySafety, outcome.Verdict);
        Assert.Contains("CPU temperature", outcome.AbortReason, StringComparison.Ordinal);
        Assert.True(outcome.ActualDuration < TimeSpan.FromSeconds(15), $"Stopped after {outcome.ActualDuration}.");
        Assert.Equal(StressSafetyPolicy.DefaultMaxCpuTemperatureC + 2, outcome.MaxTemperatureC);
        Assert.True(_workload.StopRequested);
    }

    [Fact]
    public async Task UserStop_EndsTheTestImmediately_AndKeepsTheMeasurements()
    {
        var session = await _service.StartAsync(Request(), cancellationToken: TestContext.Current.CancellationToken);
        await Task.Delay(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);

        var stopwatch = Stopwatch.StartNew();
        session.Stop(StressStopReason.UserRequest);
        var run = await session.Completion.WaitAsync(Timeout, TestContext.Current.CancellationToken);

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5), $"Stopping took {stopwatch.Elapsed}.");
        Assert.Equal(StressVerdict.Cancelled, run.Stress!.Verdict);
        var workload = Assert.Single(run.Stress.Workloads);
        Assert.NotEmpty(workload.Timeline);
    }

    [Fact]
    public async Task ThroughputPoints_CoverAtLeastHalfASecond_AndStartWithRealWork()
    {
        var session = await _service.StartAsync(Request(), cancellationToken: TestContext.Current.CancellationToken);
        await Task.Delay(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
        session.Stop(StressStopReason.UserRequest);
        var run = await session.Completion.WaitAsync(Timeout, TestContext.Current.CancellationToken);

        var timeline = Assert.Single(run.Stress!.Workloads).Timeline;
        Assert.True(timeline.Count >= 3, $"{timeline.Count} points.");
        Assert.True(timeline[0].X >= 0.5, $"First point at {timeline[0].X} s.");
        for (var i = 1; i < timeline.Count; i++)
        {
            Assert.True(timeline[i].X - timeline[i - 1].X >= 0.498, $"Points {i - 1} and {i} are {timeline[i].X - timeline[i - 1].X} s apart.");
        }

        // The simulated load does 1000 units per second: no interval may show a false drop to zero.
        Assert.All(timeline, p => Assert.InRange(p.Y, 500, 2000));
    }

    [Fact]
    public async Task ErrorsReportedByTheLoad_AreTheVerdict()
    {
        var session = await _service.StartAsync(Request(), cancellationToken: TestContext.Current.CancellationToken);
        await Task.Delay(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
        Interlocked.Add(ref _workload.Errors, 3);
        await Task.Delay(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
        session.Stop(StressStopReason.UserRequest);
        var run = await session.Completion.WaitAsync(Timeout, TestContext.Current.CancellationToken);

        Assert.Equal(StressVerdict.ErrorsDetected, run.Stress!.Verdict);
        Assert.Equal(3, run.Stress.ComputationErrors);
        Assert.Equal(3, Assert.Single(run.Stress.Workloads).Errors);
    }

    [Fact]
    public async Task LosingFocus_StopsTheTestBySafety()
    {
        var session = await _service.StartAsync(Request(), cancellationToken: TestContext.Current.CancellationToken);
        await Task.Delay(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
        session.Stop(StressStopReason.ApplicationInactive, "The application went to the background.");
        var run = await session.Completion.WaitAsync(Timeout, TestContext.Current.CancellationToken);

        Assert.Equal(StressVerdict.AbortedBySafety, run.Stress!.Verdict);
        Assert.Equal("The application went to the background.", run.Stress.AbortReason);
    }

    [Fact]
    public async Task RequestsOutsideThePolicy_AreRefusedBeforeAnyLoadStarts()
    {
        await Assert.ThrowsAsync<StressTestRejectedException>(() => _service.StartAsync(Request(seconds: 5), cancellationToken: TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<StressTestRejectedException>(() => _service.StartAsync(Request(seconds: 20 * 60), cancellationToken: TestContext.Current.CancellationToken));
        Assert.False(_workload.Started);

        var confirmed = Request(seconds: 20 * 60) with { LongRunConfirmed = true };
        Assert.True((await _service.EvaluateAsync(confirmed, TestContext.Current.CancellationToken)).Allowed);
    }

    private sealed class FakeSensors : ISensorSource
    {
        private double _cpuTemperature = 60;

        public double CpuTemperature
        {
            get => Volatile.Read(ref _cpuTemperature);
            set => Volatile.Write(ref _cpuTemperature, value);
        }

        public IReadOnlyList<SensorDescriptor> Sensors { get; } =
            [new SensorDescriptor("cpu.temperature", "CPU temperature", SensorKind.CpuTemperature, "°C", "test")];

        public IReadOnlyList<string> Diagnostics { get; } = [];

        public void Sample(Span<double> values, ReadOnlySpan<bool> enabled = default) => values[0] = CpuTemperature;

        public void Dispose()
        {
        }
    }

    /// <summary>Does 1000 work units per second of wall-clock time; errors are injected by the test.</summary>
    private sealed class FakeWorkload : IStressWorkload
    {
        private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private long _startTimestamp;
        private int _stopRequested;
        public long Errors;

        public StressComponent Component => StressComponent.Cpu;
        public string Name => "Simulated load";
        public string Unit => "units/s";
        public string ErrorDescription => "wrong result";
        public int Threads => 1;
        public IReadOnlyDictionary<string, string> Info { get; } = new Dictionary<string, string>();
        public IReadOnlyList<string> Warnings { get; } = [];
        public Task Completion => _completion.Task;
        public bool Started => Interlocked.Read(ref _startTimestamp) != 0;
        public bool StopRequested => Volatile.Read(ref _stopRequested) != 0;

        public void Start(CancellationToken cancellationToken)
        {
            Interlocked.Exchange(ref _startTimestamp, Stopwatch.GetTimestamp());
            cancellationToken.Register(() =>
            {
                Volatile.Write(ref _stopRequested, 1);
                _completion.TrySetResult();
            });
        }

        public StressCounters ReadCounters()
        {
            var start = Interlocked.Read(ref _startTimestamp);
            var work = start == 0 ? 0 : Stopwatch.GetElapsedTime(start).TotalSeconds * 1000;
            return new StressCounters(work, Interlocked.Read(ref Errors));
        }

        public void Dispose() => _completion.TrySetResult();
    }

    private sealed class FakeSource(FakeWorkload workload) : IStressWorkloadSource
    {
        public StressComponent Component => StressComponent.Cpu;

        public TestAvailability CheckAvailability(EngineEnvironment environment, StressWorkloadOptions options) => TestAvailability.Supported;

        public IStressWorkload Create(StressWorkloadOptions options, EngineEnvironment environment) => workload;
    }
}
