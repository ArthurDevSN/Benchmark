using System.Diagnostics;
using HardwareBenchmark.Application.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace HardwareBenchmark.Application.Monitoring;

/// <summary>One sampling pass. <see cref="Values"/> follows the order of <see cref="MonitoringService.Sensors"/>; NaN = not sampled or unavailable.</summary>
public sealed record MonitoringFrame(long Sequence, DateTimeOffset Timestamp, double ElapsedSeconds, double[] Values)
{
    public double this[int sensorIndex] => sensorIndex >= 0 && sensorIndex < Values.Length ? Values[sensorIndex] : double.NaN;
}

/// <summary>What a consumer wants to sample, and how often.</summary>
public sealed record MonitoringRequest
{
    public TimeSpan Interval { get; init; } = MonitoringService.DefaultInterval;

    /// <summary>Sensors to sample. Null = every sensor.</summary>
    public Func<SensorDescriptor, bool>? Filter { get; init; }
}

/// <summary>Current / min / max / average of a sensor since the last reset (NaN samples ignored).</summary>
public readonly record struct SensorStatistics(double Current, double Min, double Max, double Average, long Count)
{
    public bool HasValue => Count > 0;
}

/// <summary>Cost of sampling, measured by the service itself.</summary>
public readonly record struct MonitoringOverhead(double AverageSampleMilliseconds, double PercentOfOneCore, TimeSpan Interval, long Samples);

/// <summary>
/// Samples the platform sensors on a dedicated thread. Consumers acquire leases: the service samples the union of
/// the sensors requested by the active leases at the shortest requested interval, and stops sampling entirely when
/// no lease is active, so monitoring costs nothing when nobody looks at it. Values are kept in fixed-size ring
/// buffers (no allocation per sensor and sample) for the charts.
/// </summary>
public sealed class MonitoringService : IDisposable
{
    public const int DefaultHistoryCapacity = 3600;
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan MinimumInterval = TimeSpan.FromMilliseconds(250);
    public static readonly TimeSpan MaximumInterval = TimeSpan.FromSeconds(10);

    private readonly Func<ISensorSource> _sourceFactory;
    private readonly ILogger _logger;
    private readonly int _historyCapacity;
    private readonly Lock _gate = new();
    private readonly List<MonitoringLease> _leases = [];
    private readonly AutoResetEvent _wake = new(false);
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private Task? _initialization;
    private ISensorSource? _source;
    private SensorDescriptor[] _sensors = [];
    private IReadOnlyList<string> _diagnostics = [];
    private Thread? _thread;
    private volatile bool _disposed;
    private int _leaseVersion;

    // Guarded by _gate.
    private double[][] _history = [];
    private readonly double[] _historyTime;
    private int _historyHead;
    private int _historyCount;
    private Accumulator[] _statistics = [];
    private MonitoringFrame? _latest;
    private double _averageSampleSeconds;
    private long _samples;
    private TimeSpan _interval = DefaultInterval;
    private bool _sampleErrorLogged;

    public MonitoringService(Func<ISensorSource> sourceFactory, ILogger<MonitoringService>? logger = null, int historyCapacity = DefaultHistoryCapacity)
    {
        ArgumentNullException.ThrowIfNull(sourceFactory);
        ArgumentOutOfRangeException.ThrowIfLessThan(historyCapacity, 2);
        _sourceFactory = sourceFactory;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
        _historyCapacity = historyCapacity;
        _historyTime = new double[historyCapacity];
    }

    /// <summary>Raised on the sampling thread after each pass. Handlers must be quick and must not block.</summary>
    public event EventHandler<MonitoringFrame>? FrameAvailable;

    public bool IsInitialized => Volatile.Read(ref _source) is not null;

    public IReadOnlyList<SensorDescriptor> Sensors => _sensors;

    public IReadOnlyList<string> Diagnostics => _diagnostics;

    public int HistoryCapacity => _historyCapacity;

    public MonitoringFrame? Latest
    {
        get
        {
            lock (_gate)
            {
                return _latest;
            }
        }
    }

    public bool IsSampling
    {
        get
        {
            lock (_gate)
            {
                return _leases.Count > 0;
            }
        }
    }

    public MonitoringOverhead Overhead
    {
        get
        {
            lock (_gate)
            {
                var percent = _interval.TotalSeconds > 0 ? _averageSampleSeconds / _interval.TotalSeconds * 100 : 0;
                return new MonitoringOverhead(_averageSampleSeconds * 1000, percent, _interval, _samples);
            }
        }
    }

    /// <summary>Discovers the sensors (once). Discovery can take a moment (driver libraries, device enumeration).</summary>
    public Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_gate)
        {
            _initialization ??= Task.Run(Initialize, CancellationToken.None);
            return _initialization.WaitAsync(cancellationToken);
        }
    }

    public int IndexOf(string sensorId) => Array.FindIndex(_sensors, s => string.Equals(s.Id, sensorId, StringComparison.Ordinal));

    public int IndexOf(SensorKind kind) => Array.FindIndex(_sensors, s => s.Kind == kind);

    /// <summary>Starts sampling the requested sensors until the lease is disposed.</summary>
    public async Task<MonitoringLease> AcquireAsync(MonitoringRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        var interval = request.Interval < MinimumInterval ? MinimumInterval : request.Interval > MaximumInterval ? MaximumInterval : request.Interval;
        var mask = new bool[_sensors.Length];
        for (var i = 0; i < mask.Length; i++)
        {
            mask[i] = request.Filter?.Invoke(_sensors[i]) ?? true;
        }

        var lease = new MonitoringLease(this, interval, mask);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _leases.Add(lease);
            _leaseVersion++;
            if (_thread is null)
            {
                _thread = new Thread(SamplingLoop)
                {
                    IsBackground = true,
                    Name = "hb-monitoring",

                    // Keeps sampling (and the stress safety checks that run on each frame) on time under full load.
                    Priority = ThreadPriority.AboveNormal,
                };
                _thread.Start();
            }
        }

        _wake.Set();
        return lease;
    }

    /// <summary>Copies the history of a sensor in chronological order (x = seconds since the service started).</summary>
    public int CopyHistory(int sensorIndex, Span<double> times, Span<double> values)
    {
        lock (_gate)
        {
            if ((uint)sensorIndex >= (uint)_history.Length)
            {
                return 0;
            }

            var count = Math.Min(_historyCount, Math.Min(times.Length, values.Length));
            var start = (_historyHead - count + _historyCapacity) % _historyCapacity;
            var series = _history[sensorIndex];
            for (var i = 0; i < count; i++)
            {
                var slot = (start + i) % _historyCapacity;
                times[i] = _historyTime[slot];
                values[i] = series[slot];
            }

            return count;
        }
    }

    /// <summary>
    /// Copies the sum of several sensors' histories sample by sample (for example the read throughput of all disks), in
    /// chronological order. A sample is NaN only when none of the sensors had a value at that time.
    /// </summary>
    public int CopyHistoryTotal(IReadOnlyList<int> sensorIndexes, Span<double> times, Span<double> values)
    {
        ArgumentNullException.ThrowIfNull(sensorIndexes);
        lock (_gate)
        {
            if (_history.Length == 0 || _historyCapacity == 0)
            {
                return 0;
            }

            var count = Math.Min(_historyCount, Math.Min(times.Length, values.Length));
            var start = (_historyHead - count + _historyCapacity) % _historyCapacity;
            for (var i = 0; i < count; i++)
            {
                var slot = (start + i) % _historyCapacity;
                times[i] = _historyTime[slot];
                var total = double.NaN;
                foreach (var index in sensorIndexes)
                {
                    if ((uint)index < (uint)_history.Length && double.IsFinite(_history[index][slot]))
                    {
                        total = double.IsNaN(total) ? _history[index][slot] : total + _history[index][slot];
                    }
                }

                values[i] = total;
            }

            return count;
        }
    }

    public int HistoryCount
    {
        get
        {
            lock (_gate)
            {
                return _historyCount;
            }
        }
    }

    public SensorStatistics GetStatistics(int sensorIndex)
    {
        lock (_gate)
        {
            return (uint)sensorIndex < (uint)_statistics.Length ? _statistics[sensorIndex].ToStatistics() : default;
        }
    }

    public void ResetStatistics()
    {
        lock (_gate)
        {
            Array.Clear(_statistics);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _wake.Set();
        if (_thread is { } thread && thread != Thread.CurrentThread)
        {
            thread.Join();
        }

        _source?.Dispose();
    }

    internal void Release(MonitoringLease lease)
    {
        lock (_gate)
        {
            if (_leases.Remove(lease))
            {
                _leaseVersion++;
            }
        }

        if (!_disposed)
        {
            _wake.Set();
        }
    }

    private void Initialize()
    {
        ISensorSource source;
        try
        {
            source = _sourceFactory();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Sensor discovery failed");
            source = new EmptySensorSource($"Sensor discovery failed: {ex.Message}");
        }

        var sensors = source.Sensors.ToArray();
        lock (_gate)
        {
            _sensors = sensors;
            _diagnostics = source.Diagnostics;
            _history = new double[sensors.Length][];
            for (var i = 0; i < sensors.Length; i++)
            {
                _history[i] = new double[_historyCapacity];
            }

            _statistics = new Accumulator[sensors.Length];
            Volatile.Write(ref _source, source);
        }

        if (_disposed)
        {
            source.Dispose();
            return;
        }

        _logger.LogInformation("Monitoring: {Count} sensors discovered, {Diagnostics} diagnostics", sensors.Length, source.Diagnostics.Count);
    }

    private void SamplingLoop()
    {
        var source = _source!;
        var count = _sensors.Length;
        var values = new double[count];
        var mask = new bool[count];
        var version = -1;
        var nextDue = 0L;
        while (!_disposed)
        {
            TimeSpan interval;
            lock (_gate)
            {
                if (_leases.Count == 0)
                {
                    interval = Timeout.InfiniteTimeSpan;
                }
                else
                {
                    if (version != _leaseVersion)
                    {
                        version = _leaseVersion;
                        Array.Clear(mask);
                        foreach (var lease in _leases)
                        {
                            for (var i = 0; i < count; i++)
                            {
                                mask[i] |= lease.Mask[i];
                            }
                        }
                    }

                    interval = _leases.Min(l => l.Interval);
                    _interval = interval;
                }
            }

            if (interval == Timeout.InfiniteTimeSpan)
            {
                _wake.WaitOne();
                nextDue = 0;
                continue;
            }

            var now = Stopwatch.GetTimestamp();
            if (nextDue != 0 && now < nextDue)
            {
                _wake.WaitOne(Stopwatch.GetElapsedTime(now, nextDue));
                continue;
            }

            nextDue = (nextDue == 0 || now - nextDue > Stopwatch.Frequency) ? now : nextDue;
            nextDue += (long)(interval.TotalSeconds * Stopwatch.Frequency);
            Sample(source, values, mask);
        }
    }

    private void Sample(ISensorSource source, double[] values, bool[] mask)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            source.Sample(values, mask);
        }
        catch (Exception ex)
        {
            Array.Fill(values, double.NaN);
            if (!_sampleErrorLogged)
            {
                _sampleErrorLogged = true;
                _logger.LogWarning(ex, "Sensor sampling failed");
            }
        }

        var cost = Stopwatch.GetElapsedTime(started).TotalSeconds;
        var frameValues = (double[])values.Clone();
        MonitoringFrame frame;
        lock (_gate)
        {
            _samples++;

            // The first pass includes JIT compilation and opening the sensor files: the second one replaces it.
            _averageSampleSeconds = _samples <= 2 ? cost : (_averageSampleSeconds * 0.9) + (cost * 0.1);
            frame = new MonitoringFrame(_samples, DateTimeOffset.UtcNow, _clock.Elapsed.TotalSeconds, frameValues);
            _historyTime[_historyHead] = frame.ElapsedSeconds;
            for (var i = 0; i < frameValues.Length; i++)
            {
                _history[i][_historyHead] = frameValues[i];
                _statistics[i].Add(frameValues[i]);
            }

            _historyHead = (_historyHead + 1) % _historyCapacity;
            _historyCount = Math.Min(_historyCount + 1, _historyCapacity);
            _latest = frame;
        }

        if (FrameAvailable is { } handlers)
        {
            foreach (var handler in handlers.GetInvocationList().Cast<EventHandler<MonitoringFrame>>())
            {
                try
                {
                    handler(this, frame);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Monitoring frame handler failed");
                }
            }
        }
    }

    private struct Accumulator
    {
        private double _current;
        private double _min;
        private double _max;
        private double _sum;
        private long _count;

        public void Add(double value)
        {
            if (double.IsNaN(value))
            {
                return;
            }

            _current = value;
            if (_count == 0)
            {
                _min = value;
                _max = value;
            }
            else
            {
                _min = Math.Min(_min, value);
                _max = Math.Max(_max, value);
            }

            _sum += value;
            _count++;
        }

        public readonly SensorStatistics ToStatistics() =>
            _count == 0 ? new SensorStatistics(double.NaN, double.NaN, double.NaN, double.NaN, 0) : new SensorStatistics(_current, _min, _max, _sum / _count, _count);
    }

    private sealed class EmptySensorSource(string diagnostic) : ISensorSource
    {
        public IReadOnlyList<SensorDescriptor> Sensors => [];

        public IReadOnlyList<string> Diagnostics { get; } = [diagnostic];

        public void Sample(Span<double> values, ReadOnlySpan<bool> enabled = default)
        {
        }

        public void Dispose()
        {
        }
    }
}

/// <summary>Keeps the requested sensors sampled until disposed.</summary>
public sealed class MonitoringLease : IDisposable
{
    private readonly MonitoringService _owner;
    private int _disposed;

    internal MonitoringLease(MonitoringService owner, TimeSpan interval, bool[] mask)
    {
        _owner = owner;
        Interval = interval;
        Mask = mask;
    }

    public TimeSpan Interval { get; }

    internal bool[] Mask { get; }

    public bool Includes(int sensorIndex) => (uint)sensorIndex < (uint)Mask.Length && Mask[sensorIndex];

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _owner.Release(this);
        }
    }
}
