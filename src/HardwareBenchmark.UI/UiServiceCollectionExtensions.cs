using HardwareBenchmark.UI.Services;
using HardwareBenchmark.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HardwareBenchmark.UI;

public static class UiServiceCollectionExtensions
{
    /// <summary>
    /// Registers the user interface services and the view models of the screens. Every screen is a singleton: it keeps
    /// its state (filters, live results, running stress test) while the user navigates. The host adds the platform,
    /// application, GPU and infrastructure services.
    /// </summary>
    public static IServiceCollection AddHardwareBenchmarkUi(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<SettingsService>();
        services.TryAddSingleton<HardwareInfoService>();
        services.TryAddSingleton<HistoryService>();
        services.TryAddSingleton<NavigationService>();
        services.TryAddSingleton<DialogService>();
        services.TryAddSingleton<FileService>();
        services.TryAddSingleton<AppActivityService>();
        services.TryAddSingleton<ExportService>();
        services.TryAddSingleton<BenchmarkSession>();

        services.TryAddSingleton<MainViewModel>();
        services.TryAddSingleton<DashboardViewModel>();
        services.TryAddSingleton<SystemInfoViewModel>();
        services.TryAddSingleton<CpuPageViewModel>();
        services.TryAddSingleton<GpuPageViewModel>();
        services.TryAddSingleton<MemoryPageViewModel>();
        services.TryAddSingleton<StoragePageViewModel>();
        services.TryAddSingleton<StressViewModel>();
        services.TryAddSingleton<MonitoringViewModel>();
        services.TryAddSingleton<HistoryViewModel>();
        services.TryAddSingleton<ComparisonViewModel>();
        services.TryAddSingleton<SettingsViewModel>();
        services.TryAddSingleton<AboutViewModel>();
        services.TryAddSingleton<RunDetailViewModel>();
        return services;
    }
}
