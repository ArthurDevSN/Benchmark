using Avalonia;
using Avalonia.iOS;
using Foundation;
using HardwareBenchmark.Application;
using HardwareBenchmark.Application.Abstractions;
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

namespace HardwareBenchmark.iOS;

/// <summary>
/// iOS head: composition root and Avalonia start-up. Avalonia builds the application through
/// <see cref="CreateAppBuilder"/>, which hands the service provider to the shared <see cref="App"/> exactly like the
/// desktop head does (the type argument of the base class is therefore never instantiated).
/// </summary>
[Register("AppDelegate")]
public sealed partial class AppDelegate : AvaloniaAppDelegate<Avalonia.Application>
{
    private ServiceProvider? _services;

    /// <summary>Called by UIKit on the main thread when the application has launched.</summary>
    protected override AppBuilder CreateAppBuilder()
    {
        var dataDirectory = DataDirectory();
        Log.Logger = LoggingSetup.CreateConfiguration(AppPaths.LogDirectory(dataDirectory)).CreateLogger();
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Log.Fatal(e.ExceptionObject as Exception, "Unhandled exception");
            Log.CloseAndFlush();
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error(e.Exception, "Unobserved task exception");
            e.SetObserved();
        };

        Log.Information(
            "HardwareBenchmark starting: {Os} {Version} on {Model}, {Architecture}, .NET {Runtime}, data in {DataDirectory}",
            UIKit.UIDevice.CurrentDevice.SystemName,
            UIKit.UIDevice.CurrentDevice.SystemVersion,
            IosNative.SysctlString("hw.machine"),
            System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture,
            Environment.Version,
            dataDirectory);

        // UIKit state is read here, on the main thread; the battery monitor then follows its change notifications.
        // iOS ends the process without notice, so the provider is not disposed: the history database commits every
        // write and the log sink is unbuffered.
        var battery = new IosBatteryMonitor();
        _services = BuildServices(dataDirectory, battery, IosHardwareInfoProvider.ReadDeviceNames());
        return AppBuilder.Configure(() => new App(_services)).UseiOS(this);
    }

    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder) =>
        base.CustomizeAppBuilder(builder)
            .WithInterFont()
            .LogToDelegate(message => Log.ForContext("SourceContext", "Avalonia").Warning("{Message}", message), AvaloniaLogLevel.Warning);

    /// <summary>Library/Application Support/HardwareBenchmark inside the app sandbox (Apple's place for app data).</summary>
    private static string DataDirectory()
    {
        var support = NSFileManager.DefaultManager.GetUrls(NSSearchPathDirectory.ApplicationSupportDirectory, NSSearchPathDomain.User);
        var root = support.Length > 0 && support[0].Path is { Length: > 0 } path ? path : AppPaths.DefaultDataDirectory();
        return Path.Combine(root, "HardwareBenchmark");
    }

    private static ServiceProvider BuildServices(string dataDirectory, IosBatteryMonitor battery, IosDeviceNames names)
    {
        var services = new ServiceCollection();
        services.AddLogging(builder => builder.ClearProviders().SetMinimumLevel(LogLevel.Information).AddSerilog(Log.Logger, dispose: false));

        // iOS providers first: AddPlatformServices keeps registrations that already exist.
        services.AddSingleton<IHardwareInfoProvider>(_ => new IosHardwareInfoProvider(battery, names));
        services.AddSingleton<Func<ISensorSource>>(() => new IosSensorSource(battery));
        services.AddPlatformServices();
        services.AddHardwareBenchmarkApplication();

        // No Metal backend yet: registered so that the GPU page explains why the GPU tests are unavailable.
        services.AddGpuEngine();
        services.AddHardwareBenchmarkInfrastructure(dataDirectory);
        services.AddHardwareBenchmarkUi();
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }
}
