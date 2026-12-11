using System.Globalization;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Application.Localization;
using HardwareBenchmark.Domain.Benchmarks;
using HardwareBenchmark.Domain.Hardware;
using HardwareBenchmark.Engine.Abstractions;

namespace HardwareBenchmark.Application.Stress;

/// <summary>Limits that apply to one stress test (shown to the user and recorded with the result).</summary>
public sealed record StressSafetyLimits
{
    public required TimeSpan MaxDuration { get; init; }

    /// <summary>Stop temperature of the CPU. Null when no CPU temperature sensor exists.</summary>
    public double? MaxCpuTemperatureC { get; init; }

    public double? MaxGpuTemperatureC { get; init; }
    public bool HasThermalSensors { get; init; }
    public bool HasOsThermalState { get; init; }
    public double MinBatteryPercent { get; init; } = StressSafetyPolicy.MinBatteryPercent;
    public double MinAvailableMemoryPercent { get; init; } = StressSafetyPolicy.MinAvailableMemoryPercent;
    public bool StopOnSeriousThermalState { get; init; }

    public IReadOnlyList<string> Describe()
    {
        var list = new List<string>
        {
            string.Create(CultureInfo.InvariantCulture, $"Maximum duration: {MaxDuration.TotalMinutes:F0} min"),
        };
        if (MaxCpuTemperatureC is { } cpu)
        {
            list.Add(string.Create(CultureInfo.InvariantCulture, $"Stops when the CPU reaches {cpu:F0} °C"));
        }

        if (MaxGpuTemperatureC is { } gpu)
        {
            list.Add(string.Create(CultureInfo.InvariantCulture, $"Stops when the GPU reaches {gpu:F0} °C"));
        }

        if (HasOsThermalState)
        {
            list.Add(StopOnSeriousThermalState ? "Stops when the OS reports serious thermal pressure" : "Stops when the OS reports critical thermal pressure");
        }

        list.Add(string.Create(CultureInfo.InvariantCulture, $"Stops on battery below {MinBatteryPercent:F0} %"));
        list.Add(string.Create(CultureInfo.InvariantCulture, $"Stops when available memory falls below {MinAvailableMemoryPercent:F0} %"));
        list.Add("Stops when the application loses focus or is suspended");
        return list;
    }
}

/// <summary>Whether a stress test may start, why not, its limits and the warnings to show before it starts.</summary>
public sealed record StressPreflight(bool Allowed, Notice? Reason, StressSafetyLimits Limits, IReadOnlyList<Notice> Warnings)
{
    public bool RequiresConfirmation(TimeSpan duration) => duration >= StressSafetyPolicy.ConfirmationThreshold;
}

/// <summary>
/// Safety rules of the stress tests. The application never changes clocks, voltages, fan curves or thermal limits:
/// it only generates load, watches what the platform reports and stops early. Without trustworthy thermal
/// information long tests are refused, and mobile devices get stricter limits.
/// </summary>
public static class StressSafetyPolicy
{
    public const double DefaultMaxCpuTemperatureC = 95;
    public const double DefaultMaxGpuTemperatureC = 90;
    public const double MinUserTemperatureC = 50;
    public const double MaxUserTemperatureC = 100;

    /// <summary>Stop at least this far below the hardware's own high/critical threshold.</summary>
    public const double HardwareLimitMarginC = 5;

    public const double MinBatteryPercent = 20;
    public const double StartMinBatteryPercent = 30;
    public const double MinAvailableMemoryPercent = 5;

    public static readonly TimeSpan MinimumDuration = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan ConfirmationThreshold = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan DesktopMaxDuration = TimeSpan.FromHours(2);
    public static readonly TimeSpan MobileMaxDuration = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan DesktopMaxDurationWithoutSensors = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan MobileMaxDurationWithoutSensors = TimeSpan.FromMinutes(5);

    public static StressPreflight Evaluate(
        StressTestRequest request,
        IReadOnlyList<SensorDescriptor> sensors,
        PowerInfo power,
        BatteryInfo? battery,
        EngineEnvironment environment,
        IReadOnlyDictionary<StressComponent, TestAvailability> workloads)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sensors);
        ArgumentNullException.ThrowIfNull(power);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(workloads);

        var usesCpu = request.Kind is StressTestKind.Cpu or StressTestKind.Memory or StressTestKind.Combined;
        var usesGpu = request.Kind is StressTestKind.Gpu or StressTestKind.Combined;
        var cpuSensor = sensors.FirstOrDefault(s => s.Kind == SensorKind.CpuTemperature);
        var gpuSensor = sensors.FirstOrDefault(s => s.Kind == SensorKind.GpuTemperature);
        var osThermal = power.ThermalState != OsThermalState.Unknown;
        var hasSensors = (!usesCpu || cpuSensor is not null) && (!usesGpu || gpuSensor is not null);

        var maxDuration = environment.IsMobile
            ? (hasSensors || osThermal ? MobileMaxDuration : MobileMaxDurationWithoutSensors)
            : (hasSensors || osThermal ? DesktopMaxDuration : DesktopMaxDurationWithoutSensors);
        var limits = new StressSafetyLimits
        {
            MaxDuration = maxDuration,
            MaxCpuTemperatureC = usesCpu && cpuSensor is not null ? Limit(request.MaxCpuTemperatureC ?? DefaultMaxCpuTemperatureC, cpuSensor.Limit) : null,
            MaxGpuTemperatureC = usesGpu && gpuSensor is not null ? Limit(request.MaxGpuTemperatureC ?? DefaultMaxGpuTemperatureC, gpuSensor.Limit) : null,
            HasThermalSensors = hasSensors,
            HasOsThermalState = osThermal,
            StopOnSeriousThermalState = environment.IsMobile,
        };

        var warnings = new List<Notice>();
        if (!hasSensors)
        {
            warnings.Add(osThermal
                ? Notice.Keyed("notice.noSensorsOsThermal", "No temperature sensor is readable: the test relies on the operating system's thermal state.")
                : Notice.Keyed(
                    "notice.noThermalInfo",
                    string.Create(CultureInfo.InvariantCulture, $"No temperature sensor or OS thermal state is available: tests are limited to {maxDuration.TotalMinutes:F0} minutes and rely on the hardware's own protections."),
                    maxDuration.TotalMinutes));
        }

        if (power.Source == PowerSource.Battery)
        {
            warnings.Add(Notice.Keyed("notice.onBattery", "Running on battery: connect the charger for sustained results."));
        }

        Notice? reason = null;
        foreach (var component in Components(request.Kind))
        {
            if (!workloads.TryGetValue(component, out var availability))
            {
                if (request.Kind != StressTestKind.Combined || component != StressComponent.Gpu)
                {
                    reason = Notice.Keyed("notice.workloadMissing", $"The {component} stress workload is not available in this build of the application.", component.ToString());
                }
                else
                {
                    warnings.Add(Notice.Keyed("notice.gpuMissing", "The GPU workload is not available: the combined test loads the CPU and memory only."));
                }
            }
            else if (!availability.IsSupported)
            {
                if (request.Kind == StressTestKind.Combined && component == StressComponent.Gpu)
                {
                    warnings.Add(Notice.Keyed("notice.gpuUnavailable", $"The GPU workload cannot run ({availability.Reason}): the combined test loads the CPU and memory only.", availability.Reason ?? string.Empty));
                }
                else
                {
                    reason = availability.Reason is { } why ? Notice.Of(why) : Notice.Keyed("notice.workloadUnavailable", "This stress workload cannot run on this device.");
                }
            }
        }

        if (request.Duration < MinimumDuration)
        {
            reason = Notice.Keyed("notice.minDuration", string.Create(CultureInfo.InvariantCulture, $"The minimum duration is {MinimumDuration.TotalSeconds:F0} seconds."), MinimumDuration.TotalSeconds);
        }
        else if (request.Duration > maxDuration)
        {
            reason = hasSensors || osThermal
                ? Notice.Keyed("notice.maxDuration", string.Create(CultureInfo.InvariantCulture, $"The maximum duration on this device is {maxDuration.TotalMinutes:F0} minutes."), maxDuration.TotalMinutes)
                : Notice.Keyed(
                    "notice.maxDurationNoThermal",
                    string.Create(CultureInfo.InvariantCulture, $"The maximum duration on this device is {maxDuration.TotalMinutes:F0} minutes because no temperature information is available."),
                    maxDuration.TotalMinutes);
        }
        else if (request.Duration >= ConfirmationThreshold && !request.LongRunConfirmed)
        {
            reason = Notice.Keyed("notice.confirmLong", "Stress tests of 10 minutes or longer must be confirmed by the user.");
        }
        else if (power.ThermalState is OsThermalState.Serious or OsThermalState.Critical)
        {
            reason = Notice.Keyed(
                $"notice.thermal{power.ThermalState}",
                $"The operating system already reports {power.ThermalState.ToString().ToLowerInvariant()} thermal pressure: let the device cool down first.");
        }
        else if (battery is { State: BatteryState.Discharging, ChargePercent: { } charge } && charge < StartMinBatteryPercent)
        {
            reason = Notice.Keyed(
                "notice.lowBattery",
                string.Create(CultureInfo.InvariantCulture, $"Battery charge is {charge:F0} %: connect the charger or charge above {StartMinBatteryPercent:F0} % first."),
                charge,
                StartMinBatteryPercent);
        }

        return new StressPreflight(reason is null, reason, limits, warnings);
    }

    public static IReadOnlyList<StressComponent> Components(StressTestKind kind) => kind switch
    {
        StressTestKind.Cpu => [StressComponent.Cpu],
        StressTestKind.Memory => [StressComponent.Memory],
        StressTestKind.Gpu => [StressComponent.Gpu],
        StressTestKind.Combined => [StressComponent.Cpu, StressComponent.Memory, StressComponent.Gpu],
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    private static double Limit(double requested, double? hardwareLimit)
    {
        var limit = Math.Clamp(requested, MinUserTemperatureC, MaxUserTemperatureC);
        return hardwareLimit is { } hw && hw - HardwareLimitMarginC < limit ? hw - HardwareLimitMarginC : limit;
    }
}
