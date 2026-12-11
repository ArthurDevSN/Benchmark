using HardwareBenchmark.Domain.Benchmarks;

namespace HardwareBenchmark.Engine.Abstractions;

/// <summary>
/// Creates the tests of one category for a run. The CPU, memory and storage sources live in this assembly; the GPU
/// source lives in HardwareBenchmark.Engine.Gpu, so hosts without graphics support simply do not register it.
/// </summary>
public interface ITestPlanSource
{
    BenchmarkCategory Category { get; }

    TestPlan CreatePlan(ExecutionProfile profile, EngineEnvironment environment, TestPlanOptions options);
}

/// <summary>Tests of one category plus the resources they share (test files, graphics context...).</summary>
public sealed class TestPlan : IDisposable
{
    private readonly IDisposable? _resources;
    private bool _disposed;

    public TestPlan(BenchmarkCategory category, IReadOnlyList<IBenchmarkTest> tests, IDisposable? resources = null, IReadOnlyList<string>? warnings = null, string? targetPath = null)
    {
        ArgumentNullException.ThrowIfNull(tests);
        Category = category;
        Tests = tests;
        _resources = resources;
        Warnings = warnings ?? [];
        TargetPath = targetPath;
    }

    /// <summary>File system location used by the plan (storage tests), to identify the device under test.</summary>
    public string? TargetPath { get; }

    public BenchmarkCategory Category { get; }

    public IReadOnlyList<IBenchmarkTest> Tests { get; }

    /// <summary>Conditions that apply to every test of the plan (for example a RAM-backed storage target).</summary>
    public IReadOnlyList<string> Warnings { get; }

    /// <summary>Releases the shared resources. For storage this deletes every file the plan created.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _resources?.Dispose();
    }
}

/// <summary>User options that shape a test plan without changing the work definitions.</summary>
public sealed record TestPlanOptions
{
    public StorageTestOptions Storage { get; init; } = new();
    public GpuTestOptions Gpu { get; init; } = new();
    public Action<string>? Log { get; init; }
}

/// <summary>GPU benchmark options. Preset and resolution are part of the comparability key of every GPU result.</summary>
public sealed record GpuTestOptions
{
    public GpuQualityPreset Preset { get; init; } = GpuQualityPreset.High;
    public GpuResolution Resolution { get; init; } = GpuResolution.FullHd1080;

    /// <summary>Graphics API to use ("OpenGL", "OpenGL ES"...). Null = best available.</summary>
    public string? PreferredApi { get; init; }

    /// <summary>
    /// Run the GPU workloads even when only a software renderer (llvmpipe, WARP...) is available. Off by default: a
    /// software renderer measures the CPU. When allowed, results are labelled as software rendered and never scored.
    /// </summary>
    public bool AllowSoftwareRenderer { get; init; }
}
