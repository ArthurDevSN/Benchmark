using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Infrastructure.Export;
using HardwareBenchmark.Infrastructure.Persistence;
using HardwareBenchmark.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace HardwareBenchmark.Infrastructure;

public static class InfrastructureServiceCollectionExtensions
{
    /// <summary>Registers the local history (SQLite), settings and report exporters. Everything is stored under <paramref name="dataDirectory"/>.</summary>
    public static IServiceCollection AddHardwareBenchmarkInfrastructure(this IServiceCollection services, string? dataDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        var directory = dataDirectory ?? AppPaths.DefaultDataDirectory();
        Directory.CreateDirectory(directory);
        services.AddDbContextFactory<HistoryDbContext>(options => options.UseSqlite($"Data Source={AppPaths.DatabasePath(directory)}"));
        services.TryAddSingleton<SqliteRunRepository>();
        services.TryAddSingleton<IRunRepository>(sp => sp.GetRequiredService<SqliteRunRepository>());
        services.TryAddSingleton<ISettingsStore>(sp => new JsonSettingsStore(directory, sp.GetService<ILogger<JsonSettingsStore>>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IReportExporter, JsonReportExporter>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IReportExporter, CsvReportExporter>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IReportExporter, HtmlReportExporter>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IReportExporter, PdfReportExporter>());
        return services;
    }
}
