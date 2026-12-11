using Avalonia;
using HardwareBenchmark.Application;
using HardwareBenchmark.Engine.Gpu;
using HardwareBenchmark.Infrastructure;
using HardwareBenchmark.Infrastructure.Logging;
using HardwareBenchmark.Infrastructure.Settings;
using HardwareBenchmark.Platform;
using HardwareBenchmark.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;
using AvaloniaLogLevel = Avalonia.Logging.LogEventLevel;

namespace HardwareBenchmark.Desktop;

/// <summary>Desktop head (Windows, macOS, Linux): composition root and Avalonia start-up.</summary>
internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var dataDirectory = AppPaths.DefaultDataDirectory();
        Log.Logger = LoggingSetup.CreateConfiguration(AppPaths.LogDirectory(dataDirectory)).CreateLogger();
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Fatal(e.ExceptionObject as Exception, "Unhandled exception");
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error(e.Exception, "Unobserved task exception");
            e.SetObserved();
        };

        try
        {
            Log.Information(
                "HardwareBenchmark starting: {Os} {Architecture}, .NET {Runtime}, data in {DataDirectory}",
                System.Runtime.InteropServices.RuntimeInformation.OSDescription,
                System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture,
                Environment.Version,
                dataDirectory);
            using var services = BuildServices(dataDirectory);
            return BuildAvaloniaApp(services).StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "The application stopped because of an error");
            return 1;
        }
        finally
        {
            Log.CloseAndFlush();
        }
    }

    /// <summary>Entry point of the Avalonia previewer (the designer builds the real services, with the default data folder).</summary>
    public static AppBuilder BuildAvaloniaApp() => BuildAvaloniaApp(BuildServices(AppPaths.DefaultDataDirectory()));

    private static AppBuilder BuildAvaloniaApp(IServiceProvider services) =>
        AppBuilder.Configure(() => new App(services))
            .UsePlatformDetect()
            .WithInterFont()
            .LogToDelegate(message => Log.ForContext("SourceContext", "Avalonia").Warning("{Message}", message), AvaloniaLogLevel.Warning);

    private static ServiceProvider BuildServices(string dataDirectory)
    {
        var services = new ServiceCollection();
        services.AddLogging(builder => builder.ClearProviders().SetMinimumLevel(LogLevel.Information).AddSerilog(Log.Logger, dispose: false));
        services.AddPlatformServices();
        services.AddHardwareBenchmarkApplication();
        services.AddGpuEngine();
        services.AddHardwareBenchmarkInfrastructure(dataDirectory);
        services.AddHardwareBenchmarkUi();
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }
}
