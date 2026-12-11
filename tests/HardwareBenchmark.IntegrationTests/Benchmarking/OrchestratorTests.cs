using System.Diagnostics;
using HardwareBenchmark.Application;
using HardwareBenchmark.Application.Benchmarking;
using HardwareBenchmark.Application.Reports;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.Engine.Abstractions;
using HardwareBenchmark.Engine.Storage;
using HardwareBenchmark.Infrastructure;
using HardwareBenchmark.Platform;
using Microsoft.Extensions.DependencyInjection;

namespace HardwareBenchmark.IntegrationTests.Benchmarking;

/// <summary>
/// Real benchmark runs on this machine with the services of the applications (platform provider, engine, scoring),
/// limited to a few short tests.
/// </summary>
public sealed class OrchestratorTests : IDisposable
{
    private readonly TempDirectory _directory = new();
    private readonly ServiceProvider _services;

    public OrchestratorTests()
    {
        _services = new ServiceCollection()
            .AddLogging()
            .AddPlatformServices()
            .AddHardwareBenchmarkApplication()
            .AddHardwareBenchmarkInfrastructure(_directory.File("data"))
            .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    private BenchmarkOrchestrator Orchestrator => _services.GetRequiredService<BenchmarkOrchestrator>();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _services.Dispose();
        _directory.Dispose();
    }

    [Fact]
    public async Task QuickRun_MeasuresValidatesScoresAndSealsTheResult()
    {
        var request = new BenchmarkRequest
        {
            Categories = [BenchmarkCategory.Cpu],
            Mode = BenchmarkMode.Quick,
            TestFilter = ["cpu.st.integer", "cpu.mt.integer"],
        };

        var run = await Orchestrator.RunAsync(request, cancellationToken: Ct);

        Assert.Equal(RunStatus.Completed, run.Status);
        Assert.Equal(BenchmarkOrchestrator.SuiteVersion, run.SuiteVersion);
        Assert.Equal(["cpu.st.integer", "cpu.mt.integer"], run.Tests.Select(t => t.TestId));
        Assert.All(run.Tests, t =>
        {
            Assert.Equal(TestOutcome.Completed, t.Outcome);
            Assert.Equal(ValidationStatus.Passed, t.Validation);
            Assert.True(t.Statistics.Count >= 3, $"{t.TestId}: {t.Statistics.Count} samples.");
            Assert.True(t.Value > 0);
        });

        // Scored against the embedded calibration; partial because only 1 of 12 tests ran per group.
        var single = run.GetScore(ScoreKind.CpuSingleCore);
        Assert.NotNull(single);
        Assert.True(single.IsPartial);
        Assert.Equal(1, single.ComponentsIncluded);
        Assert.Equal(Orchestrator.Scoring.Version, single.ModelVersion);
        Assert.NotNull(run.Tests[0].Score);

        Assert.Equal(IntegrityStatus.Valid, ReportSerializer.VerifyIntegrity(run));
        Assert.False(string.IsNullOrEmpty(run.Device.Fingerprint));
        Assert.Equal(Environment.ProcessorCount, run.Conditions.LogicalProcessors);
        Assert.NotNull(run.Telemetry);
    }

    [Fact]
    public async Task Cancelling_StopsPromptly_KeepsCompletedTests_AndMarksTheRest()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var cancelledAt = 0L;
        var progress = new SynchronousProgress<BenchmarkProgress>(p =>
        {
            if (p.CompletedTest is not null && Interlocked.CompareExchange(ref cancelledAt, Stopwatch.GetTimestamp(), 0) == 0)
            {
                cancellation.Cancel();
            }
        });
        var request = new BenchmarkRequest { Categories = [BenchmarkCategory.Cpu], Mode = BenchmarkMode.Standard, CollectTelemetry = false };

        var run = await Orchestrator.RunAsync(request, progress, cancellation.Token);

        Assert.True(Stopwatch.GetElapsedTime(Interlocked.Read(ref cancelledAt)) < TimeSpan.FromSeconds(20));
        Assert.Equal(RunStatus.Cancelled, run.Status);
        Assert.Equal(TestOutcome.Completed, run.Tests[0].Outcome);
        Assert.True(run.Tests.Count > 2);
        Assert.All(run.Tests.Skip(1).Where(t => t.Outcome != TestOutcome.Unsupported), t => Assert.Equal(TestOutcome.Cancelled, t.Outcome));
        Assert.Equal(IntegrityStatus.Valid, ReportSerializer.VerifyIntegrity(run));
    }

    [Fact]
    public async Task CancelledStorageRun_LeavesNoTestFile()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var progress = new SynchronousProgress<BenchmarkProgress>(p =>
        {
            if (p.Phase == BenchmarkPhase.Running && p.TestFraction > 0.2)
            {
                cancellation.Cancel();
            }
        });
        var target = _directory.File("disk");
        Directory.CreateDirectory(target);
        var request = new BenchmarkRequest
        {
            Categories = [BenchmarkCategory.Storage],
            Mode = BenchmarkMode.Quick,
            CollectTelemetry = false,
            Storage = new StorageTestOptions { TargetDirectory = target, FileSizeBytes = StorageSession.MinimumFileSizeBytes },
        };

        var run = await Orchestrator.RunAsync(request, progress, cancellation.Token);

        Assert.Equal(RunStatus.Cancelled, run.Status);
        Assert.Empty(Directory.GetFileSystemEntries(target));
    }

    /// <summary>Reports on the calling thread (Progress&lt;T&gt; would post to the thread pool and arrive late).</summary>
    private sealed class SynchronousProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
