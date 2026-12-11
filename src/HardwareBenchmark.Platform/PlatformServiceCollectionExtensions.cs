using System.Runtime.Versioning;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Platform.Darwin;
using HardwareBenchmark.Platform.Linux;
using HardwareBenchmark.Platform.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HardwareBenchmark.Platform;

public static class PlatformServiceCollectionExtensions
{
    /// <summary>
    /// Registers the hardware information provider and a sensor source factory (<see cref="Func{ISensorSource}"/>:
    /// each monitoring session owns its source) for the current operating system. Mobile heads can register richer
    /// implementations first: existing registrations are kept.
    /// </summary>
    public static IServiceCollection AddPlatformServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (OperatingSystem.IsWindows())
        {
            AddWindows(services);
        }
        else if (OperatingSystem.IsMacOS())
        {
            AddMacOS(services);
        }
        else if (OperatingSystem.IsAndroid())
        {
            AddLinux(services, "Android");
        }
        else if (OperatingSystem.IsLinux())
        {
            AddLinux(services, "Linux");
        }
        else
        {
            services.TryAddSingleton<IHardwareInfoProvider, BasicHardwareInfoProvider>();
            services.TryAddSingleton<Func<ISensorSource>>(() => new UnsupportedPlatformSensorSource());
        }

        return services;
    }

    [SupportedOSPlatform("windows")]
    private static void AddWindows(IServiceCollection services)
    {
        services.TryAddSingleton<IHardwareInfoProvider, WindowsHardwareInfoProvider>();
        services.TryAddSingleton<Func<ISensorSource>>(() => new WindowsSensorSource());
    }

    [SupportedOSPlatform("macos")]
    private static void AddMacOS(IServiceCollection services)
    {
        services.TryAddSingleton<IHardwareInfoProvider, DarwinHardwareInfoProvider>();
        services.TryAddSingleton<Func<ISensorSource>>(() => new DarwinSensorSource());
    }

    [SupportedOSPlatform("linux")]
    [SupportedOSPlatform("android")]
    private static void AddLinux(IServiceCollection services, string platformName)
    {
        services.TryAddSingleton<IHardwareInfoProvider>(_ => new LinuxHardwareInfoProvider(new LinuxPaths(), platformName));
        services.TryAddSingleton<Func<ISensorSource>>(() => new LinuxSensorSource());
    }
}
