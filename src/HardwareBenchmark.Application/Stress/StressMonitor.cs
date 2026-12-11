using System.Diagnostics;
using HardwareBenchmark.Application.Abstractions;
using HardwareBenchmark.Application.Monitoring;
using HardwareBenchmark.Domain.Hardware;
using HardwareBenchmark.Domain.Results;
using HardwareBenchmark.Engine.Abstractions;
using Microsoft.Extensions.Logging;

namespace HardwareBenchmark.Application.Stress;

/// <summary>
/// Per-frame logic of a stress test (runs on the monitoring thread): records the throughput of every workload,
/// enforces the safety limits and gathers the evidence used for the verdict.
/// </summary>
internal sealed class StressMonitor
{
    private static readonly TimeSpan PowerPollInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan BatteryPollInterval = TimeSpan.FromSeconds(10);

    /// <summary>Minimum gap between two frames that is treated as a system suspend or a frozen process.</summary>
    private static readonly TimeSpan SuspendGap = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Shortest interval a throughput point covers. Work is counted in units (a matrix product, 64 MiB of memory, a
    /// frame): a few milliseconds (a monitoring frame right after the start, the last partial interval) hold too few of
    /// them to give a rate and would draw a false drop or peak, so a shorter interval is merged into the next point.
    /// </summary>
    private static readonly TimeSpan MinimumPointInterval = TimeSpan.FromSeconds(0.5);

    private readonly StressTestService _service;
    private readonly StressTestRequest _request;
    private readonly StressSafetyLimits _limits;
    private readonly IReadOnlyList<IStressWorkload> _workloads;
    private readonly TelemetryRecorder _telemetry;
    private readonly StressTestSession _session;
    private readonly IProgress<StressProgress>? _progress;
    private readonly bool _mobile;
    private readonly Lock _gate = new();
    private readonly TaskCompletionSource _safetyStop = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly List<DataPoint>[] _timelines;
    private readonly StressCounters[] _previous;
    private readonly long[] _errors;
    private readonly int _cpuTemperature;
    private readonly int _gpuTemperature;
    private readonly int _cpuFrequency;
    private readonly int _cpuThrottling;
    private readonly int _cpuUsage;
    private readonly int _cpuPower;
    private long _startTimestamp;
    private long _previousTimestamp;
    private long _lastPowerPoll;
    private long _lastBatteryPoll;
    private long _previousFrameTimestamp;
    private DateTimeOffset _previousFrameTime;
    private OsThermalState _thermalState;
    private OsThermalState _worstThermalState;
    private double? _maxCpuTemperature;
    private double? _maxGpuTemperature;
    private double? _throttleStart;
    private double? _throttleEnd;
    private string? _abortReason;
    private bool _running;

    public StressMonitor(
        StressTestService service,
        StressTestRequest request,
        StressSafetyLimits limits,
        IReadOnlyList<IStressWorkload> workloads,
        TelemetryRecorder telemetry,
        StressTestSession session,
        IProgress<StressProgress>? progress,
        bool mobile)
    {
        _service = service;
        _request = request;
        _limits = limits;
        _workloads = workloads;
        _telemetry = telemetry;
        _session = session;
        _progress = progress;
        _mobile = mobile;
        _timelines = workloads.Select(_ => new List<DataPoint>()).ToArray();
        _previous = new StressCounters[workloads.Count];
        _errors = new long[workloads.Count];
        var monitoring = telemetry.Monitoring;
        _cpuTemperature = monitoring.IndexOf(SensorKind.CpuTemperature);
        _gpuTemperature = monitoring.IndexOf(SensorKind.GpuTemperature);
        _cpuFrequency = monitoring.IndexOf(SensorKind.CpuFrequency);
        _cpuThrottling = monitoring.IndexOf(SensorKind.CpuThrottling);
        _cpuUsage = monitoring.IndexOf(SensorKind.CpuUsage);
        _cpuPower = monitoring.IndexOf(SensorKind.CpuPower);
    }

    /// <summary>Completes when a safety limit stopped the test.</summary>
    public Task SafetyStop => _safetyStop.Task;

    public void Begin()
    {
        lock (_gate)
        {
            _startTimestamp = Stopwatch.GetTimestamp();
            _previousTimestamp = _startTimestamp;
            _previousFrameTimestamp = _startTimestamp;
            _previousFrameTime = DateTimeOffset.UtcNow;
            _lastPowerPoll = _startTimestamp;
            _lastBatteryPoll = _startTimestamp;
            for (var i = 0; i < _workloads.Count; i++)
            {
                _previous[i] = _workloads[i].ReadCounters();
            }

            _running = true;
        }

        _telemetry.FrameRecorded += OnFrame;
    }

    public void End()
    {
        _telemetry.FrameRecorded -= OnFrame;
        lock (_gate)
        {
            if (_running)
            {
                // Final partial interval, so errors found in the last second are not lost.
                Record(Stopwatch.GetTimestamp());
            }

            _running = false;
        }
    }

    public void Abort(string reason)
    {
        lock (_gate)
        {
            _abortReason ??= reason;
        }

        _service.Logger.LogWarning("Stress test stopped by the safety policy: {Reason}", reason);
        _safetyStop.TrySetResult();
    }

    private void OnFrame(object? sender, MonitoringFrame frame)
    {
        StressProgress? snapshot;
        lock (_gate)
        {
            if (!_running)
            {
                return;
            }

            var now = Stopwatch.GetTimestamp();
            Record(now);
            Track(frame);
            CheckContinuity(frame, now);
            CheckLimits(frame, now);
            snapshot = _progress is null ? null : Snapshot(frame, now);
        }

        if (snapshot is not null)
        {
            _progress!.Report(snapshot);
        }
    }

    private void Record(long now)
    {
        var elapsed = Stopwatch.GetElapsedTime(_previousTimestamp, now);
        var point = elapsed >= MinimumPointInterval;
        var x = Math.Round(Stopwatch.GetElapsedTime(_startTimestamp, now).TotalSeconds, 3);
        for (var i = 0; i < _workloads.Count; i++)
        {
            // Errors are always current; the throughput point waits until its interval is long enough.
            var counters = _workloads[i].ReadCounters();
            _errors[i] = counters.Errors;
            if (point)
            {
                _timelines[i].Add(new DataPoint(x, (counters.Work - _previous[i].Work) / elapsed.TotalSeconds));
                _previous[i] = counters;
            }
        }

        if (point)
        {
            _previousTimestamp = now;
        }
    }

    private void Track(MonitoringFrame frame)
    {
        if (Value(frame, _cpuTemperature) is { } cpu)
        {
            _maxCpuTemperature = Math.Max(_maxCpuTemperature ?? cpu, cpu);
        }

        if (Value(frame, _gpuTemperature) is { } gpu)
        {
            _maxGpuTemperature = Math.Max(_maxGpuTemperature ?? gpu, gpu);
        }

        if (Value(frame, _cpuThrottling) is { } throttle)
        {
            _throttleStart ??= throttle;
            _throttleEnd = throttle;
        }
    }

    /// <summary>
    /// Stops the test after a system suspend (or a frozen process): the workloads did not run during the gap, so the
    /// measurement is no longer continuous. The stopwatch stops during sleep on some platforms, the wall clock does
    /// not, so the larger of both gaps is used.
    /// </summary>
    private void CheckContinuity(MonitoringFrame frame, long now)
    {
        var monotonic = Stopwatch.GetElapsedTime(_previousFrameTimestamp, now);
        var wall = frame.Timestamp - _previousFrameTime;
        _previousFrameTimestamp = now;
        _previousFrameTime = frame.Timestamp;
        var gap = wall > monotonic ? wall : monotonic;
        var limit = TimeSpan.FromTicks(Math.Max(SuspendGap.Ticks, _telemetry.Interval.Ticks * 10));
        if (_abortReason is null && gap > limit)
        {
            Abort(StressTestService.Format($"The system was suspended or the application was paused for {gap.TotalSeconds:F0} s."));
        }
    }

    private void CheckLimits(MonitoringFrame frame, long now)
    {
        if (_abortReason is not null)
        {
            return;
        }

        if (_limits.MaxCpuTemperatureC is { } cpuLimit && Value(frame, _cpuTemperature) is { } cpu && cpu >= cpuLimit)
        {
            Abort(StressTestService.Format($"CPU temperature reached {cpu:F0} °C (limit {cpuLimit:F0} °C)."));
            return;
        }

        if (_limits.MaxGpuTemperatureC is { } gpuLimit && Value(frame, _gpuTemperature) is { } gpu && gpu >= gpuLimit)
        {
            Abort(StressTestService.Format($"GPU temperature reached {gpu:F0} °C (limit {gpuLimit:F0} °C)."));
            return;
        }

        if (Stopwatch.GetElapsedTime(_lastPowerPoll, now) >= PowerPollInterval)
        {
            _lastPowerPoll = now;
            _thermalState = _service.ReadPower().ThermalState;
            if (_thermalState > _worstThermalState)
            {
                _worstThermalState = _thermalState;
            }

            if (_thermalState == OsThermalState.Critical || (_limits.StopOnSeriousThermalState && _thermalState == OsThermalState.Serious))
            {
                Abort($"The operating system reports {_thermalState.ToString().ToLowerInvariant()} thermal pressure.");
                return;
            }

            var memory = _service.ReadMemory();
            if (memory is { TotalBytes: > 0, AvailableBytes: { } available } && available * 100.0 / memory.TotalBytes.Value < _limits.MinAvailableMemoryPercent)
            {
                Abort(StressTestService.Format($"Available memory fell below {_limits.MinAvailableMemoryPercent:F0} % of the total."));
                return;
            }
        }

        if (Stopwatch.GetElapsedTime(_lastBatteryPoll, now) >= BatteryPollInterval)
        {
            _lastBatteryPoll = now;
            if (_service.ReadBattery() is { State: BatteryState.Discharging, ChargePercent: { } charge } && charge < _limits.MinBatteryPercent)
            {
                Abort(StressTestService.Format($"Battery charge fell to {charge:F0} % while discharging."));
            }
        }
    }

    private StressProgress Snapshot(MonitoringFrame frame, long now)
    {
        var elapsed = Stopwatch.GetElapsedTime(_startTimestamp, now);
        return new StressProgress
        {
            Elapsed = elapsed,
            Duration = _request.Duration,
            Fraction = Math.Clamp(elapsed / _request.Duration, 0, 1),
            Workloads = _workloads.Select((w, i) => new StressWorkloadProgress(w.Name, w.Unit, _timelines[i].Count > 0 ? _timelines[i][^1].Y : 0, _errors[i])).ToList(),
            Errors = _errors.Sum(),
            CpuTemperatureC = Value(frame, _cpuTemperature),
            GpuTemperatureC = Value(frame, _gpuTemperature),
            CpuFrequencyMHz = Value(frame, _cpuFrequency),
            CpuUsagePercent = Value(frame, _cpuUsage),
            CpuPowerW = Value(frame, _cpuPower),
            ThermalState = _thermalState,
            Message = _abortReason,
        };
    }

    /// <summary>Fills the outcome: per-workload throughput, errors, throttling evidence and verdict.</summary>
    public void Complete(StressTestOutcome outcome, StressTestSession session)
    {
        lock (_gate)
        {
            var duration = outcome.ActualDuration.TotalSeconds;
            var rampUp = Math.Min(5, duration * 0.1);
            var window = Math.Clamp(duration * 0.1, 5, 60);
            for (var i = 0; i < _workloads.Count; i++)
            {
                var workload = _workloads[i];
                var points = _timelines[i];
                var initial = Median(points.Where(p => p.X > rampUp && p.X <= rampUp + window).Select(p => p.Y)) ?? Median(points.Select(p => p.Y)) ?? 0;
                var final = Median(points.Where(p => p.X >= duration - window).Select(p => p.Y)) ?? initial;
                var total = workload.ReadCounters();
                outcome.Workloads.Add(new StressWorkloadOutcome
                {
                    Component = workload.Component.ToString(),
                    Name = workload.Name,
                    Unit = workload.Unit,
                    Threads = workload.Threads,
                    ErrorDescription = workload.ErrorDescription,
                    Errors = total.Errors,
                    InitialThroughput = Math.Round(initial, 4),
                    FinalThroughput = Math.Round(final, 4),
                    RetentionPercent = initial > 0 ? Math.Round(final / initial * 100, 2) : 0,
                    AverageThroughput = duration > 0 ? Math.Round(total.Work / duration, 4) : 0,
                    Info = workload.Info,
                    Timeline = points.Select(p => new DataPoint(p.X, Math.Round(p.Y, 4))).ToList(),
                });
                switch (workload.Component)
                {
                    case StressComponent.Cpu:
                        outcome.ComputationErrors += total.Errors;
                        break;
                    case StressComponent.Memory:
                        outcome.MemoryErrors += total.Errors;
                        break;
                    default:
                        outcome.GpuFrameMismatches += total.Errors;
                        break;
                }
            }

            outcome.MaxTemperatureC = _maxCpuTemperature;
            outcome.MaxGpuTemperatureC = _maxGpuTemperature;
            AnalyzeFrequency(outcome, rampUp);
            var evidence = outcome.Evidence;
            var throttleEvents = _throttleEnd - _throttleStart;
            if (throttleEvents is > 0)
            {
                evidence.Add(StressTestService.Format($"The CPU reported {throttleEvents:F0} thermal throttling event(s)."));
            }

            if (_worstThermalState >= OsThermalState.Serious)
            {
                evidence.Add($"The operating system reported {_worstThermalState.ToString().ToLowerInvariant()} thermal pressure.");
            }

            if (_limits.MaxCpuTemperatureC is { } limit && _maxCpuTemperature is { } max && max >= limit - 5)
            {
                evidence.Add(StressTestService.Format($"CPU temperature reached {max:F0} °C (stop limit {limit:F0} °C)."));
            }

            var frequencyDrop = outcome.MaxFrequencyMHz is { } fMax && outcome.MinFrequencyMHz is { } fMin && fMin < fMax * 0.85;
            var hot = _limits.MaxCpuTemperatureC is { } l && _maxCpuTemperature >= l - 10;
            outcome.ThrottlingDetected = throttleEvents is > 0 || _worstThermalState >= OsThermalState.Serious || (frequencyDrop && hot);

            var minRetention = outcome.Workloads.Count > 0 ? outcome.Workloads.Min(w => w.RetentionPercent) : 100;
            foreach (var w in outcome.Workloads.Where(w => w.RetentionPercent is > 0 and < 90))
            {
                evidence.Add(StressTestService.Format($"{w.Name}: throughput fell from {w.InitialThroughput:G4} to {w.FinalThroughput:G4} {w.Unit} ({w.RetentionPercent:F1} % retained)."));
            }

            foreach (var w in outcome.Workloads.Where(w => w.Errors > 0))
            {
                evidence.Add(StressTestService.Format($"{w.Name}: {w.Errors} error(s) — {w.ErrorDescription}."));
            }

            var errors = outcome.ComputationErrors + outcome.MemoryErrors + outcome.GpuFrameMismatches;
            if (_abortReason is not null)
            {
                outcome.Verdict = StressVerdict.AbortedBySafety;
                outcome.AbortReason = _abortReason;
            }
            else if (session.StopReason == StressStopReason.ApplicationInactive)
            {
                outcome.Verdict = StressVerdict.AbortedBySafety;
                outcome.AbortReason = session.StopMessage ?? "The application became inactive (focus lost or suspended).";
            }
            else if (session.StopReason == StressStopReason.UserRequest)
            {
                outcome.Verdict = errors > 0 ? StressVerdict.ErrorsDetected : StressVerdict.Cancelled;
                outcome.AbortReason = session.StopMessage ?? "Stopped by the user.";
            }
            else if (errors > 0)
            {
                outcome.Verdict = StressVerdict.ErrorsDetected;
            }
            else if (minRetention is > 0 and < 90)
            {
                outcome.Verdict = outcome.ThrottlingDetected ? StressVerdict.ThermalThrottling : StressVerdict.PerformanceDegradation;
            }
            else
            {
                outcome.Verdict = throttleEvents is > 0 || _worstThermalState >= OsThermalState.Serious ? StressVerdict.ThermalThrottling : StressVerdict.Stable;
            }

            if (!_limits.HasThermalSensors)
            {
                evidence.Add("No temperature sensor was available: thermal throttling can only be inferred from throughput.");
            }

            if (_mobile)
            {
                evidence.Add("Mobile device: the operating system may lower clocks to protect the battery and skin temperature.");
            }
        }
    }

    private void AnalyzeFrequency(StressTestOutcome outcome, double rampUp)
    {
        var channel = _cpuFrequency < 0 ? null : _telemetry.ToTrace().Channels.FirstOrDefault(c => c.SensorId == _telemetry.Monitoring.Sensors[_cpuFrequency].Id);
        if (channel is null || channel.Points.Count < 3)
        {
            return;
        }

        // 10-sample rolling averages smooth out scheduler noise before looking for a sustained drop.
        var values = channel.Points.Where(p => p.X >= rampUp).Select(p => p.Y).ToList();
        if (values.Count < 3)
        {
            return;
        }

        var window = Math.Min(10, values.Count);
        var averages = new List<double>();
        for (var i = 0; i + window <= values.Count; i++)
        {
            averages.Add(values.Skip(i).Take(window).Average());
        }

        outcome.MaxFrequencyMHz = Math.Round(averages.Max(), 0);
        outcome.MinFrequencyMHz = Math.Round(averages.Min(), 0);
        if (outcome.MinFrequencyMHz < outcome.MaxFrequencyMHz * 0.85)
        {
            outcome.Evidence.Add(StressTestService.Format($"Average CPU frequency varied between {outcome.MaxFrequencyMHz:F0} and {outcome.MinFrequencyMHz:F0} MHz."));
        }
    }

    private static double? Value(MonitoringFrame frame, int index)
    {
        if (index < 0)
        {
            return null;
        }

        var value = frame[index];
        return double.IsNaN(value) ? null : value;
    }

    private static double? Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        if (sorted.Length == 0)
        {
            return null;
        }

        var mid = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
    }
}
