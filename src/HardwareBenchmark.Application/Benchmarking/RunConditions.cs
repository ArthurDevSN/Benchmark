using System.Globalization;
using HardwareBenchmark.Domain.Hardware;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.Engine.Runtime;

namespace HardwareBenchmark.Application.Benchmarking;

/// <summary>Records the conditions of a run and warns about those known to distort measurements.</summary>
public static class RunConditions
{
    public const double BackgroundLoadWarningPercent = 10;

    public static ExecutionConditions Capture(
        HardwareSnapshot hardware,
        PowerInfo power,
        double? cpuTemperature,
        double? backgroundLoad,
        TimeSpan? monitoringInterval,
        bool pinThreads)
    {
        ArgumentNullException.ThrowIfNull(hardware);
        ArgumentNullException.ThrowIfNull(power);
        var warnings = new List<string>();
        if (RuntimeInfo.DebuggerAttached)
        {
            warnings.Add("A debugger is attached: results are not representative.");
        }

        if (!RuntimeInfo.IsOptimizedBuild)
        {
            warnings.Add("The benchmark engine was compiled without optimizations (Debug build): results are not representative.");
        }

        if (!RuntimeInfo.HighResolutionTimer)
        {
            warnings.Add("No high-resolution timer is available: short measurements are less precise.");
        }

        if (power.Source == PowerSource.Battery)
        {
            warnings.Add("Running on battery: the power policy may limit performance.");
        }

        if (power.LowPowerMode == true)
        {
            warnings.Add("Low power mode is enabled: performance is limited by the operating system.");
        }

        if (power.ThermalState is OsThermalState.Serious or OsThermalState.Critical)
        {
            warnings.Add($"The operating system reports thermal pressure ({power.ThermalState}) before the run.");
        }

        if (backgroundLoad is > BackgroundLoadWarningPercent)
        {
            warnings.Add(string.Create(CultureInfo.InvariantCulture,
                $"Background CPU load was {backgroundLoad:F0} % before the run: close other applications for repeatable results."));
        }

        // The provider's verdict comes first: a hypervisor is also present on a physical Windows machine with Hyper-V
        // or virtualization-based security, which runs as the root partition and is not a guest. The hypervisor alone
        // decides only when the provider could not tell.
        if (hardware.System.IsVirtualMachine ?? hardware.Cpu.Hypervisor is not null)
        {
            var hypervisor = hardware.Cpu.Hypervisor is { } name ? $" ({name})" : string.Empty;
            warnings.Add($"Running in a virtual machine{hypervisor}: results depend on the host and on other guests.");
        }

        return new ExecutionConditions
        {
            RuntimeVersion = RuntimeInfo.FrameworkDescription,
            RuntimeIdentifier = RuntimeInfo.RuntimeIdentifier,
            ProcessArchitecture = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString(),
            CodeGeneration = RuntimeInfo.CodeGeneration,
            GarbageCollector = RuntimeInfo.GarbageCollector,
            IsOptimizedBuild = RuntimeInfo.IsOptimizedBuild,
            DebuggerAttached = RuntimeInfo.DebuggerAttached,
            HighResolutionTimer = RuntimeInfo.HighResolutionTimer,
            TimerFrequencyHz = RuntimeInfo.TimerFrequency,
            LogicalProcessors = Environment.ProcessorCount,
            ThreadAffinity = pinThreads && ThreadAffinity.IsSupported,
            PowerAtStart = power,
            CpuTemperatureAtStartC = cpuTemperature,
            BackgroundCpuLoadPercent = backgroundLoad is { } load ? Math.Round(load, 1) : null,
            MonitoringIntervalMs = monitoringInterval?.TotalMilliseconds,
            Warnings = warnings,
        };
    }
}
