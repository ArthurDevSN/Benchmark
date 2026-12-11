using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Domain.Results;

namespace HardwareBenchmark.Application.Monitoring;

/// <summary>Records a subset of the sensors into a <see cref="TelemetryTrace"/> while a run executes.</summary>
public sealed class TelemetryRecorder : IDisposable
{
    /// <summary>Sensors recorded during benchmarks: aggregates only (no per-core or per-disk series) to keep the overhead minimal.</summary>
    public static readonly IReadOnlySet<SensorKind> BenchmarkKinds = new HashSet<SensorKind>
    {
        SensorKind.CpuUsage,
        SensorKind.CpuFrequency,
        SensorKind.CpuTemperature,
        SensorKind.CpuPower,
        SensorKind.CpuThrottling,
        SensorKind.GpuUsage,
        SensorKind.GpuFrequency,
        SensorKind.GpuTemperature,
        SensorKind.GpuPower,
        SensorKind.MemoryLoad,
        SensorKind.BatteryCharge,
    };

    private readonly MonitoringService _monitoring;
    private readonly MonitoringLease _lease;
    private readonly int[] _sensorIndices;
    private readonly List<DataPoint>[] _points;
    private readonly Lock _gate = new();
    private readonly double _startElapsed;
    private TaskCompletionSource<bool>? _frameWaiter;
    private int _framesWanted;
    private int _frames;
    private MonitoringFrame? _latest;
    private bool _disposed;

    private TelemetryRecorder(MonitoringService monitoring, MonitoringLease lease, double startElapsed)
    {
        _monitoring = monitoring;
        _lease = lease;
        _startElapsed = startElapsed;
        _sensorIndices = Enumerable.Range(0, monitoring.Sensors.Count).Where(lease.Includes).ToArray();
        _points = _sensorIndices.Select(_ => new List<DataPoint>()).ToArray();
        monitoring.FrameAvailable += OnFrame;
    }

    /// <summary>Raised on the monitoring thread for every frame recorded.</summary>
    public event EventHandler<MonitoringFrame>? FrameRecorded;

    public MonitoringService Monitoring => _monitoring;

    public TimeSpan Interval => _lease.Interval;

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

    public static async Task<TelemetryRecorder> StartAsync(MonitoringService monitoring, TimeSpan interval, Func<SensorDescriptor, bool> filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(monitoring);
        var lease = await monitoring.AcquireAsync(new MonitoringRequest { Interval = interval, Filter = filter }, cancellationToken).ConfigureAwait(false);
        return new TelemetryRecorder(monitoring, lease, monitoring.Latest?.ElapsedSeconds ?? 0);
    }

    /// <summary>Waits until <paramref name="frames"/> frames have been recorded (rate sensors need two samples), or the timeout.</summary>
    public async Task WaitForFramesAsync(int frames, TimeSpan timeout, CancellationToken cancellationToken)
    {
        Task wait;
        lock (_gate)
        {
            if (_frames >= frames)
            {
                return;
            }

            _framesWanted = frames;
            _frameWaiter = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            wait = _frameWaiter.Task;
        }

        try
        {
            await wait.WaitAsync(timeout, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
        }
    }

    /// <summary>Latest value of the first sensor of <paramref name="kind"/> (NaN-free), or null.</summary>
    public double? LatestValue(SensorKind kind)
    {
        var index = _monitoring.IndexOf(kind);
        var frame = Latest;
        if (index < 0 || frame is null || !_lease.Includes(index))
        {
            return null;
        }

        var value = frame[index];
        return double.IsNaN(value) ? null : value;
    }

    public TelemetryTrace ToTrace()
    {
        lock (_gate)
        {
            var trace = new TelemetryTrace { IntervalMs = _lease.Interval.TotalMilliseconds };
            for (var i = 0; i < _sensorIndices.Length; i++)
            {
                if (_points[i].Count == 0)
                {
                    continue;
                }

                var sensor = _monitoring.Sensors[_sensorIndices[i]];
                trace.Channels.Add(new TelemetryChannel
                {
                    SensorId = sensor.Id,
                    Name = sensor.Name,
                    Unit = sensor.Unit,
                    Points = [.. _points[i]],
                });
            }

            return trace;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        _monitoring.FrameAvailable -= OnFrame;
        _lease.Dispose();
    }

    private void OnFrame(object? sender, MonitoringFrame frame)
    {
        TaskCompletionSource<bool>? release = null;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            var x = Math.Round(frame.ElapsedSeconds - _startElapsed, 3);
            for (var i = 0; i < _sensorIndices.Length; i++)
            {
                var value = frame[_sensorIndices[i]];
                if (!double.IsNaN(value))
                {
                    _points[i].Add(new DataPoint(x, Math.Round(value, 3)));
                }
            }

            _latest = frame;
            _frames++;
            if (_frameWaiter is not null && _frames >= _framesWanted)
            {
                release = _frameWaiter;
                _frameWaiter = null;
            }
        }

        release?.TrySetResult(true);
        FrameRecorded?.Invoke(this, frame);
    }
}
