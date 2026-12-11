using HardwareBenchmark.Domain.Benchmarks;

namespace HardwareBenchmark.Application.Settings;

public enum AppTheme
{
    System,
    Light,
    Dark,
}

/// <summary>User preferences, stored locally as JSON.</summary>
public sealed record AppSettings
{
    /// <summary>"system", "en" or "pt-BR".</summary>
    public string Language { get; init; } = "system";

    public AppTheme Theme { get; init; } = AppTheme.System;
    public BenchmarkMode DefaultMode { get; init; } = BenchmarkMode.Standard;
    public int MonitoringIntervalMs { get; init; } = 1000;

    /// <summary>Folder (on the drive to test) where the storage test creates its own temporary folder. Null = application data folder.</summary>
    public string? StorageTargetDirectory { get; init; }

    /// <summary>Storage test file size. Null = the mode's default.</summary>
    public int? StorageFileSizeMiB { get; init; }

    public bool StorageDirectIo { get; init; } = true;
    public GpuQualityPreset GpuPreset { get; init; } = GpuQualityPreset.High;
    public GpuResolution GpuResolution { get; init; } = GpuResolution.FullHd1080;

    /// <summary>"OpenGL" or "OpenGL ES". Null = automatic (the best API the platform offers).</summary>
    public string? GpuApi { get; init; }

    /// <summary>
    /// Run the GPU workloads on a software renderer (llvmpipe, WARP...) when no GPU driver is available. Off by default:
    /// such results measure the CPU; they are labelled as software rendered and never scored.
    /// </summary>
    public bool GpuAllowSoftwareRenderer { get; init; }
    public double StressMaxCpuTemperatureC { get; init; } = 95;
    public double StressMaxGpuTemperatureC { get; init; } = 90;
    public bool PinThreads { get; init; }
    public bool CollectTelemetry { get; init; } = true;
    public bool IncludeHostNameInExports { get; init; }
    public bool DetectRegressions { get; init; } = true;

    public AppSettings Normalize() => this with
    {
        MonitoringIntervalMs = Math.Clamp(MonitoringIntervalMs, 250, 10_000),
        StorageFileSizeMiB = StorageFileSizeMiB is { } size ? Math.Clamp(size, 64, 64 * 1024) : null,
        StressMaxCpuTemperatureC = Math.Clamp(StressMaxCpuTemperatureC, 50, 100),
        StressMaxGpuTemperatureC = Math.Clamp(StressMaxGpuTemperatureC, 50, 100),
        Language = Language is "en" or "pt-BR" ? Language : "system",
        GpuApi = GpuApi is "OpenGL" or "OpenGL ES" ? GpuApi : null,
    };
}
