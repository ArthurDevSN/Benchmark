using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Application.Benchmarking;
using HardwareBenchmark.Application.Monitoring;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Hardware;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.Engine.Abstractions;
using HardwareBenchmark.Platform;
using Moq;
using TestResult = HardwareBenchmark.Domain.Results.TestResult;

namespace HardwareBenchmark.UnitTests.Benchmarking;

/// <summary>
/// Order of the results of a run, and the progress reported while it runs, with test doubles only (no workload runs).
/// Unsupported tests are known while the plan is built, before anything runs; they must still be listed where the plan
/// puts them.
/// </summary>
public sealed class OrchestratorOrderTests : IDisposable
{
    private readonly MonitoringService _monitoring = new(() => new UnsupportedPlatformSensorSource());

    public void Dispose() => _monitoring.Dispose();

    [Fact]
    public async Task UnsupportedTests_KeepTheirPlaceInThePlan()
    {
        var run = await Orchestrator(new FakeSource(
                new FakeTest("cpu.st.integer", supported: true),
                new FakeTest("cpu.isa.avx512.st", supported: false),
                new FakeTest("cpu.isa.aes.st", supported: true)))
            .RunAsync(Request(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(["cpu.st.integer", "cpu.isa.avx512.st", "cpu.isa.aes.st"], run.Tests.Select(t => t.TestId));
        Assert.Equal([TestOutcome.Completed, TestOutcome.Unsupported, TestOutcome.Completed], run.Tests.Select(t => t.Outcome));
    }

    [Fact]
    public async Task CancelledTests_KeepTheirPlaceInThePlan()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var run = await Orchestrator(new FakeSource(
                new FakeTest("cpu.st.integer", supported: true, onRun: cancellation.Cancel),
                new FakeTest("cpu.isa.avx512.st", supported: false),
                new FakeTest("cpu.isa.aes.st", supported: true)))
            .RunAsync(Request(), cancellationToken: cancellation.Token);

        Assert.Equal(RunStatus.Cancelled, run.Status);
        Assert.Equal(["cpu.st.integer", "cpu.isa.avx512.st", "cpu.isa.aes.st"], run.Tests.Select(t => t.TestId));
        Assert.Equal([TestOutcome.Completed, TestOutcome.Unsupported, TestOutcome.Cancelled], run.Tests.Select(t => t.Outcome));
    }

    [Fact]
    public async Task CompletedTestProgress_CountsEachTestOnce()
    {
        var progress = new RecordingProgress();
        await Orchestrator(new FakeSource(
                new FakeTest("cpu.st.integer", supported: true),
                new FakeTest("cpu.isa.avx512.st", supported: true),
                new FakeTest("cpu.isa.aes.st", supported: true)))
            .RunAsync(Request(), progress, TestContext.Current.CancellationToken);

        // Every test is estimated at one second, so each finished test adds a third of the run.
        var completed = progress.Reports.Where(p => p.CompletedTest is not null).ToList();
        Assert.Equal(["cpu.st.integer", "cpu.isa.avx512.st", "cpu.isa.aes.st"], completed.Select(p => p.CompletedTest!.TestId));
        Assert.Collection(
            completed,
            p => Assert.Equal(1 / 3.0, p.OverallFraction, 9),
            p => Assert.Equal(2 / 3.0, p.OverallFraction, 9),
            p => Assert.Equal(1.0, p.OverallFraction, 9));
        Assert.All(progress.Reports, p => Assert.InRange(p.OverallFraction, 0, 1));
    }

    private static BenchmarkRequest Request() => new() { Categories = [BenchmarkCategory.Cpu], Mode = BenchmarkMode.Quick, CollectTelemetry = false };

    private BenchmarkOrchestrator Orchestrator(ITestPlanSource source)
    {
        var hardware = new Mock<IHardwareInfoProvider>();
        hardware.SetupGet(h => h.PlatformName).Returns("Test");
        hardware.Setup(h => h.Capture(It.IsAny<CancellationToken>())).Returns(new HardwareSnapshot());
        hardware.Setup(h => h.ReadPowerState()).Returns(new PowerInfo { Source = PowerSource.Ac });
        hardware.Setup(h => h.ReadMemory()).Returns(new MemoryInfo { TotalBytes = 16L << 30, AvailableBytes = 8L << 30 });
        hardware.Setup(h => h.ReadCacheSizes()).Returns(new CacheSizes());
        return new BenchmarkOrchestrator(hardware.Object, _monitoring, [source], new ExecutionGate());
    }

    /// <summary>Returns a fixed result at once; <paramref name="onRun"/> runs before it returns (to cancel the run).</summary>
    private sealed class FakeTest(string id, bool supported, Action? onRun = null) : IBenchmarkTest
    {
        public TestDefinition Definition { get; } = new() { Id = id, Version = 1, Category = BenchmarkCategory.Cpu, Name = id, Unit = "Mops/s" };

        public TestAvailability CheckAvailability(EngineEnvironment environment) =>
            supported ? TestAvailability.Supported : TestAvailability.Unsupported("Not supported by this processor.");

        public TimeSpan EstimateDuration(ExecutionProfile profile, EngineEnvironment environment) => TimeSpan.FromSeconds(1);

        public Task<TestResult> RunAsync(TestExecutionContext context)
        {
            onRun?.Invoke();
            return Task.FromResult(TestData.Result(id, 1000, "Mops/s"));
        }
    }

    /// <summary>Keeps every report, in order, on the reporting thread (<see cref="Progress{T}"/> would post them later).</summary>
    private sealed class RecordingProgress : IProgress<BenchmarkProgress>
    {
        private readonly List<BenchmarkProgress> _reports = [];

        public IReadOnlyList<BenchmarkProgress> Reports
        {
            get
            {
                lock (_reports)
                {
                    return [.. _reports];
                }
            }
        }

        public void Report(BenchmarkProgress value)
        {
            lock (_reports)
            {
                _reports.Add(value);
            }
        }
    }

    private sealed class FakeSource(params IBenchmarkTest[] tests) : ITestPlanSource
    {
        public BenchmarkCategory Category => BenchmarkCategory.Cpu;

        public TestPlan CreatePlan(ExecutionProfile profile, EngineEnvironment environment, TestPlanOptions options) => new(Category, tests);
    }
}
