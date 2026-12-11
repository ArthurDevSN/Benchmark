using System.Collections.Concurrent;
using System.Diagnostics;
using HardwareBenchmark.Engine.Gpu.Context;

namespace HardwareBenchmark.Engine.Gpu;

/// <summary>Outcome of opening a graphics context: the driver information, or why no context could be created.</summary>
public sealed record GpuProbeResult
{
    public GpuApiInfo? Info { get; init; }
    public string? Error { get; init; }

    /// <summary>Every attempt that failed before the result (EGL devices, API versions...).</summary>
    public IReadOnlyList<string> Diagnostics { get; init; } = [];

    public TimeSpan Duration { get; init; }

    public bool IsAvailable => Info is not null;
}

/// <summary>
/// Opens a context once per API preference and caches what the driver reports. The probe runs on its own thread with
/// a timeout, so a broken driver cannot block the caller (the information screen, the test plan...).
/// </summary>
public static class GpuProbe
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    private static readonly ConcurrentDictionary<string, Lazy<GpuProbeResult>> Cache = new(StringComparer.Ordinal);

    public static GpuProbeResult Probe(GpuApi? preferred = null) =>
        Cache.GetOrAdd(preferred?.ToString() ?? "auto", _ => new Lazy<GpuProbeResult>(() => Run(preferred))).Value;

    private static GpuProbeResult Run(GpuApi? preferred)
    {
        var watch = Stopwatch.StartNew();
        try
        {
            // The diagnostics list is only read once the probe thread has finished with it.
            var result = GpuThread.Run("hb-gpu-probe", () =>
            {
                var diagnostics = new List<string>();
                try
                {
                    using var context = GpuContextFactory.Create(preferred, diagnostics);
                    return new GpuProbeResult { Info = GpuApiInfo.Query(context), Diagnostics = diagnostics };
                }
                catch (GpuUnavailableException ex)
                {
                    return new GpuProbeResult { Error = ex.Message, Diagnostics = diagnostics };
                }
            }, Timeout);
            return result with { Duration = watch.Elapsed };
        }
        catch (Exception ex) when (ex is TimeoutException or DllNotFoundException or EntryPointNotFoundException or InvalidOperationException)
        {
            return new GpuProbeResult { Error = ex.Message, Duration = watch.Elapsed };
        }
    }
}
