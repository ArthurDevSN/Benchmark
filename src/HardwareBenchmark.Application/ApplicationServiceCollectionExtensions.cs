using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Application.Benchmarking;
using HardwareBenchmark.Application.Monitoring;
using HardwareBenchmark.Application.Stress;
using HardwareBenchmark.Engine;
using HardwareBenchmark.Engine.Abstractions;
using HardwareBenchmark.Engine.Stress;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace HardwareBenchmark.Application;

public static class ApplicationServiceCollectionExtensions
{
    /// <summary>
    /// Registers the orchestration services and the CPU, memory and storage engines. Hosts add the platform services
    /// (IHardwareInfoProvider, Func&lt;ISensorSource&gt;) and, when available, the GPU engine sources.
    /// </summary>
    public static IServiceCollection AddHardwareBenchmarkApplication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<ExecutionGate>();
        services.TryAddSingleton(sp => new MonitoringService(
            sp.GetRequiredService<Func<ISensorSource>>(),
            sp.GetService<ILogger<MonitoringService>>()));
        services.TryAddSingleton<BenchmarkOrchestrator>();
        services.TryAddSingleton<StressTestService>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ITestPlanSource, CpuTestPlanSource>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ITestPlanSource, MemoryTestPlanSource>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ITestPlanSource, StorageTestPlanSource>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IStressWorkloadSource, CpuStressWorkloadSource>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IStressWorkloadSource, MemoryStressWorkloadSource>());
        return services;
    }
}
