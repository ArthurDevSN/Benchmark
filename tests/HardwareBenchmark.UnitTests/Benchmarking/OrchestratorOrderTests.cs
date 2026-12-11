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
/// Order of the results of a run, with test doubles only (no workload runs). Unsupported tests are known while the
/// plan is built, before anything runs; they must still be listed where the plan puts them.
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

    private sealed class FakeSource(params IBenchmarkTest[] tests) : ITestPlanSource
    {
        public BenchmarkCategory Category => BenchmarkCategory.Cpu;

        public TestPlan CreatePlan(ExecutionProfile profile, EngineEnvironment environment, TestPlanOptions options) => new(Category, tests);
    }
}
