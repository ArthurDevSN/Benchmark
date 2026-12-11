using HardwareBenchmark.Application;
using HardwareBenchmark.Engine.Gpu;
using HardwareBenchmark.Infrastructure;
using HardwareBenchmark.Infrastructure.Logging;
using HardwareBenchmark.Infrastructure.Settings;
using HardwareBenchmark.Platform;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Events;

namespace HardwareBenchmark.Cli;

/// <summary>Composition root of the command line tool.</summary>
internal static class CliHost
{
    public static ServiceProvider Build(string? dataDirectory, bool verbose)
    {
        var directory = string.IsNullOrWhiteSpace(dataDirectory) ? AppPaths.DefaultDataDirectory() : Path.GetFullPath(dataDirectory);
        var configuration = LoggingSetup.CreateConfiguration(AppPaths.LogDirectory(directory), verbose ? LogEventLevel.Debug : LogEventLevel.Information);
        if (verbose)
        {
            configuration = configuration.WriteTo.Console(LogEventLevel.Debug, standardErrorFromLevel: LogEventLevel.Verbose, outputTemplate: "{Timestamp:HH:mm:ss} [{Level:u3}] {Message:lj}{NewLine}{Exception}");
        }

        var logger = configuration.CreateLogger();
        var services = new ServiceCollection();
        services.AddLogging(builder => builder.ClearProviders().SetMinimumLevel(verbose ? LogLevel.Debug : LogLevel.Information).AddSerilog(logger, dispose: true));
        services.AddPlatformServices();
        services.AddHardwareBenchmarkApplication();
        services.AddGpuEngine();
        services.AddHardwareBenchmarkInfrastructure(directory);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }
}
