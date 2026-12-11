using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Application.Reports;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.Infrastructure;
using HardwareBenchmark.UnitTests;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using TestResult = HardwareBenchmark.Domain.Results.TestResult;

namespace HardwareBenchmark.IntegrationTests;

/// <summary>A directory under the system temp folder that is deleted with everything in it at the end of the test.</summary>
internal sealed class TempDirectory : IDisposable
{
    public TempDirectory()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "hb-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        // Pooled SQLite connections keep the database open (Windows refuses to delete open files).
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>The real infrastructure (SQLite history, exporters, settings) on a private data directory.</summary>
internal sealed class InfrastructureHost : IDisposable
{
    private readonly ServiceProvider _services;

    public InfrastructureHost(string dataDirectory)
    {
        _services = new ServiceCollection()
            .AddLogging()
            .AddHardwareBenchmarkInfrastructure(dataDirectory)
            .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    public IRunRepository Repository => _services.GetRequiredService<IRunRepository>();

    public IReportExporter Exporter(ReportFormat format) => _services.GetServices<IReportExporter>().Single(e => e.Format == format);

    public void Dispose() => _services.Dispose();
}

internal static class Runs
{
    /// <summary>A scored run of fixed results (see <see cref="TestData"/>), sealed with its integrity hash like a real run.</summary>
    public static BenchmarkRun Sealed(DateTimeOffset startedAt, double factor = 1, string fingerprint = "device-a", BenchmarkMode mode = BenchmarkMode.Standard, bool withMemory = false)
    {
        List<TestResult> tests =
        [
            TestData.Result("cpu.st.integer", 1000 * factor, "Mops/s", spread: 10),
            TestData.Result("cpu.st.aes", 200 * factor, "MB/s", spread: 2),
            TestData.Result("cpu.mt.integer", 4000 * factor, "Mops/s", spread: 40),
            TestData.Result("cpu.mt.aes", 800 * factor, "MB/s", spread: 8),
        ];
        if (withMemory)
        {
            tests.Add(TestData.Result("mem.read.mt", 40 * factor, "GB/s", spread: 0.5));
            tests.Add(TestData.Result("mem.latency", 100 / factor, "ns", direction: MetricDirection.LowerIsBetter, spread: 1));
        }

        return Seal(TestData.Run(startedAt, tests, fingerprint, mode));
    }

    public static BenchmarkRun Seal(BenchmarkRun run)
    {
        run.IntegrityHash = ReportSerializer.ComputeIntegrityHash(run);
        return run;
    }
}
