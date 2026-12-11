using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Engine.Abstractions;
using HardwareBenchmark.Engine.Cpu;
using HardwareBenchmark.Engine.Memory;
using HardwareBenchmark.Engine.Storage;

namespace HardwareBenchmark.Engine;

public sealed class CpuTestPlanSource : ITestPlanSource
{
    public BenchmarkCategory Category => BenchmarkCategory.Cpu;

    public TestPlan CreatePlan(ExecutionProfile profile, EngineEnvironment environment, TestPlanOptions options) =>
        new(Category, CpuTestCatalog.Create(profile));
}

public sealed class MemoryTestPlanSource : ITestPlanSource
{
    public BenchmarkCategory Category => BenchmarkCategory.Memory;

    public TestPlan CreatePlan(ExecutionProfile profile, EngineEnvironment environment, TestPlanOptions options) =>
        new(Category, MemoryTestCatalog.Create(profile, environment));
}

/// <summary>Storage plan: disposing it deletes every file created by its tests (see <see cref="StorageSession"/>).</summary>
public sealed class StorageTestPlanSource : ITestPlanSource
{
    public BenchmarkCategory Category => BenchmarkCategory.Storage;

    public TestPlan CreatePlan(ExecutionProfile profile, EngineEnvironment environment, TestPlanOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var plan = StorageTestCatalog.Create(profile, environment, options.Storage, options.Log);

        // Session warnings (free space, RAM-backed target...) are already part of every storage result.
        return new TestPlan(Category, plan.Tests, plan, targetPath: plan.Session.Directory);
    }
}
