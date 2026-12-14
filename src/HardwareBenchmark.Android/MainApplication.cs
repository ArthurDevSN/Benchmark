using Android.Runtime;
using Avalonia;
using Avalonia.Android;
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
using AndroidApplicationAttribute = Android.App.ApplicationAttribute;
using AvaloniaLogLevel = Avalonia.Logging.LogEventLevel;

namespace HardwareBenchmark.Android;

/// <summary>
/// Android head: composition root and Avalonia start-up. Avalonia builds the application through
/// <see cref="CreateAppBuilder"/>, which hands the service provider to the shared <see cref="App"/> exactly like the
/// desktop head does (the type argument of the base class is therefore never instantiated).
/// </summary>
[AndroidApplication]
public sealed class MainApplication : AvaloniaAndroidApplication<Avalonia.Application>
{
    private ServiceProvider? _services;

    public MainApplication(nint javaReference, JniHandleOwnership transfer)
        : base(javaReference, transfer)
    {
    }

    public override void OnCreate()
    {
#if AOT_COMPILED
        HardwareBenchmark.Engine.Runtime.RuntimeInfo.AheadOfTimeWithJit = true;
#endif

        // App-private internal storage: no storage permission is needed and nothing outside the sandbox is touched
        // (the storage benchmark creates its temporary files below this folder by default).
        var dataDirectory = Path.Combine(FilesDir?.AbsolutePath ?? AppPaths.DefaultDataDirectory(), "HardwareBenchmark");
        Log.Logger = LoggingSetup.CreateConfiguration(AppPaths.LogDirectory(dataDirectory)).CreateLogger();
        AndroidEnvironment.UnhandledExceptionRaiser += (_, e) =>
        {
            Log.Fatal(e.Exception, "Unhandled exception");
            Log.CloseAndFlush();
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error(e.Exception, "Unobserved task exception");
            e.SetObserved();
        };

        Log.Information(
            "HardwareBenchmark starting: Android {Release} (API {Api}) on {Manufacturer} {Model}, {Architecture}, .NET {Runtime}, data in {DataDirectory}",
            global::Android.OS.Build.VERSION.Release,
            (int)global::Android.OS.Build.VERSION.SdkInt,
            global::Android.OS.Build.Manufacturer,
            global::Android.OS.Build.Model,
            System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture,
            Environment.Version,
            dataDirectory);

        // The process ends without notice on Android (there is no reliable exit callback), so the provider is not
        // disposed: the history database commits every write and the log sink is unbuffered.
        _services = BuildServices(this, dataDirectory);
        base.OnCreate();
    }

    protected override AppBuilder CreateAppBuilder() =>
        AppBuilder.Configure(() => new App(_services ?? throw new InvalidOperationException("The services are built in OnCreate.")))
            .UseAndroid();

    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder) =>
        base.CustomizeAppBuilder(builder)
            .WithInterFont()
            .LogToDelegate(message => Log.ForContext("SourceContext", "Avalonia").Warning("{Message}", message), AvaloniaLogLevel.Warning);

    private static ServiceProvider BuildServices(global::Android.Content.Context context, string dataDirectory)
    {
        var services = new ServiceCollection();
        services.AddLogging(builder => builder.ClearProviders().SetMinimumLevel(LogLevel.Information).AddSerilog(Log.Logger, dispose: false));

        // Android providers first: AddPlatformServices keeps registrations that already exist.
        services.AddSingleton<IHardwareInfoProvider>(_ => new AndroidHardwareInfoProvider(context));
        services.AddSingleton<Func<ISensorSource>>(() => new AndroidSensorSource(context));
        services.AddPlatformServices();
        services.AddHardwareBenchmarkApplication();
        services.AddGpuEngine();
        services.AddHardwareBenchmarkInfrastructure(dataDirectory);
        services.AddHardwareBenchmarkUi();
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }
}
