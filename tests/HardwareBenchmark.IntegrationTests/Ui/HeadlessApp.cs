using Avalonia;
using Avalonia.Headless;
using HardwareBenchmark.Application;
using HardwareBenchmark.Engine.Gpu;
using HardwareBenchmark.Infrastructure;
using HardwareBenchmark.Platform;
using HardwareBenchmark.UI;
using Microsoft.Extensions.DependencyInjection;

[assembly: AvaloniaTestApplication(typeof(HardwareBenchmark.IntegrationTests.Ui.HeadlessApp))]

namespace HardwareBenchmark.IntegrationTests.Ui;

/// <summary>
/// The real application (same services as the desktop head, real Skia rendering) on Avalonia's headless platform.
/// Its data directory is a temporary folder deleted when the test process exits.
/// </summary>
public static class HeadlessApp
{
    private static readonly Lazy<ServiceProvider> LazyServices = new(Build);

    public static IServiceProvider Services => LazyServices.Value;

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure(() => new App(Services))
            .UseSkia()
            .WithInterFont()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    private static ServiceProvider Build()
    {
        var data = Path.Combine(Path.GetTempPath(), "hb-ui-tests-" + Guid.NewGuid().ToString("N"));
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try
            {
                Directory.Delete(data, recursive: true);
            }
            catch (IOException)
            {
            }
        };

        return new ServiceCollection()
            .AddLogging()
            .AddPlatformServices()
            .AddHardwareBenchmarkApplication()
            .AddGpuEngine()
            .AddHardwareBenchmarkInfrastructure(data)
            .AddHardwareBenchmarkUi()
            .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }
}
