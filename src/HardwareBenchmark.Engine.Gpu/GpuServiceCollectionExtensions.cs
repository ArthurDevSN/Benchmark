using HardwareBenchmark.Engine.Abstractions;
using HardwareBenchmark.Engine.Gpu.Stress;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HardwareBenchmark.Engine.Gpu;

public static class GpuServiceCollectionExtensions
{
    /// <summary>Adds the GPU benchmark, the GPU stress workload and the graphics context description. Hosts without a graphics stack simply do not call it.</summary>
    public static IServiceCollection AddGpuEngine(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ITestPlanSource, GpuTestPlanSource>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IStressWorkloadSource, GpuStressWorkloadSource>());
        services.TryAddSingleton<IGraphicsInfoProvider, GpuGraphicsInfoProvider>();
        return services;
    }
}
