using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Domain.Hardware;
using HardwareBenchmark.Engine.Abstractions;

namespace HardwareBenchmark.UI.Services;

/// <summary>
/// Hardware identification for the screens. The capture (which can take seconds) runs on the thread pool and is
/// cached until <c>refresh</c> is requested.
/// </summary>
public sealed class HardwareInfoService
{
    private readonly IHardwareInfoProvider _provider;
    private readonly IGraphicsInfoProvider? _graphics;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Task<GraphicsContextSummary>> _graphicsCache = new(StringComparer.Ordinal);
    private Task<HardwareSnapshot>? _snapshot;

    public HardwareInfoService(IHardwareInfoProvider provider, IEnumerable<IGraphicsInfoProvider> graphics)
    {
        _provider = provider ?? throw new ArgumentNullException(nameof(provider));
        _graphics = graphics?.FirstOrDefault();
    }

    public string PlatformName => _provider.PlatformName;

    /// <summary>False when this build has no graphics engine (the GPU screen then explains why).</summary>
    public bool HasGraphicsEngine => _graphics is not null;

    public HardwareSnapshot? Latest => _snapshot is { IsCompletedSuccessfully: true } task ? task.Result : null;

    public event EventHandler<HardwareSnapshot>? SnapshotUpdated;

    public Task<HardwareSnapshot> GetSnapshotAsync(bool refresh = false)
    {
        lock (_gate)
        {
            if (refresh || _snapshot is null || _snapshot.IsFaulted || _snapshot.IsCanceled)
            {
                _snapshot = CaptureAsync();
            }

            return _snapshot;
        }
    }

    /// <summary>Renderer, driver and limits of the graphics API (null API = best available). Cached per API.</summary>
    public Task<GraphicsContextSummary> GetGraphicsAsync(string? preferredApi, bool refresh = false)
    {
        if (_graphics is null)
        {
            return Task.FromResult(new GraphicsContextSummary { Error = "This build does not include the graphics engine." });
        }

        var key = preferredApi ?? string.Empty;
        lock (_gate)
        {
            if (refresh || !_graphicsCache.TryGetValue(key, out var task) || task.IsFaulted)
            {
                var provider = _graphics;
                task = Task.Run(() => provider.Describe(preferredApi));
                _graphicsCache[key] = task;
            }

            return task;
        }
    }

    public MemoryInfo ReadMemory() => _provider.ReadMemory();

    private async Task<HardwareSnapshot> CaptureAsync()
    {
        var snapshot = await Task.Run(() => _provider.Capture()).ConfigureAwait(true);
        SnapshotUpdated?.Invoke(this, snapshot);
        return snapshot;
    }
}
