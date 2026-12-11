using System.Diagnostics;
using Silk.NET.OpenGL;

namespace HardwareBenchmark.Engine.Gpu.Rendering;

/// <summary>Measurement settings of one GPU workload (derived from the execution profile).</summary>
internal sealed record FrameLoopSettings
{
    public required TimeSpan WarmUp { get; init; }
    public required TimeSpan Duration { get; init; }

    /// <summary>The measured phase continues past <see cref="Duration"/> until this many frames completed (or <see cref="TimeLimit"/>).</summary>
    public required int MinFrames { get; init; }

    /// <summary>Hard limit of the measured phase, for renderers that need seconds per frame.</summary>
    public TimeSpan TimeLimit => (Duration * 3) + TimeSpan.FromSeconds(10);

    /// <summary>A frame that is not finished after this long is treated as a driver hang.</summary>
    public TimeSpan FrameTimeout { get; init; } = TimeSpan.FromSeconds(120);
}

/// <summary>Completion intervals of the measured frames.</summary>
internal sealed class FrameTimes
{
    public required double[] Seconds { get; init; }
    public required int WarmUpFrames { get; init; }
    public required TimeSpan WarmUpDuration { get; init; }
    public required TimeSpan MeasuredDuration { get; init; }

    /// <summary>The measured phase ended at <see cref="FrameLoopSettings.TimeLimit"/> before reaching the minimum frame count.</summary>
    public required bool StoppedByTimeLimit { get; init; }
}

/// <summary>
/// Frame pacing: each frame is followed by a fence; at most <see cref="MaxFramesInFlight"/> frames are queued, so the
/// CPU records frame n+1 while the GPU executes frame n (like a game) without letting the driver buffer an unbounded
/// number of frames. A frame's time is the interval between the completion of its fence and the previous one, which is
/// the GPU-bound frame rate when the GPU is the bottleneck. Nothing is presented, so VSync never limits the rate.
/// <para>Only intervals measured with the pipeline full are recorded: frames keep flowing from the warm-up into the
/// measured phase (the first measured interval starts at the completion of a warm-up frame), and the frames still in
/// flight when the measured phase ends are drained without being recorded. Filling or draining the pipeline would
/// otherwise add one long and one short frame, which matters when a renderer only completes a few frames.</para>
/// </summary>
internal static class FrameLoop
{
    public const int MaxFramesInFlight = 2;

    /// <param name="render">Records the commands of frame n (a pure function of n).</param>
    public static FrameTimes Run(GL gl, Action<int> render, FrameLoopSettings settings, Action<double>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(gl);
        ArgumentNullException.ThrowIfNull(render);
        ArgumentNullException.ThrowIfNull(settings);
        var fences = new FenceQueue(gl, settings.FrameTimeout, cancellationToken);
        try
        {
            // Warm-up: shader compilation on first use, clock ramp-up, driver caches. At least two frames, unless a
            // single frame already takes twice the warm-up time (software rendering of large frames).
            var warm = Stopwatch.StartNew();
            var warmFrames = 0;
            while (warmFrames < 1 || warm.Elapsed < settings.WarmUp || (warmFrames < 2 && warm.Elapsed < settings.WarmUp * 2))
            {
                cancellationToken.ThrowIfCancellationRequested();
                render(warmFrames++);
                fences.Push();
                while (fences.Count >= MaxFramesInFlight)
                {
                    fences.WaitOldest();
                }

                progress?.Invoke(0.15 * Math.Min(1, warm.Elapsed / settings.WarmUp));
            }

            warm.Stop();

            // Measured phase: the animation restarts at frame 0 so every device measures the same frame sequence. The
            // warm-up frames still in flight complete first; their completions only start the clock.
            var pendingWarmUp = fences.Count;
            var times = new List<double>(4096);
            var clock = Stopwatch.StartNew();
            long? last = pendingWarmUp == 0 ? Stopwatch.GetTimestamp() : null;
            var frame = 0;
            var limited = false;
            void Complete(long completed)
            {
                if (pendingWarmUp > 0)
                {
                    pendingWarmUp--;
                }
                else if (last is { } previous)
                {
                    times.Add((completed - previous) / (double)Stopwatch.Frequency);
                }

                last = completed;
            }

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                render(frame++);
                fences.Push();
                while (fences.Count >= MaxFramesInFlight)
                {
                    Complete(fences.WaitOldest());
                }

                var elapsed = clock.Elapsed;
                progress?.Invoke(0.15 + (0.85 * Math.Min(1, elapsed / settings.Duration)));
                if (elapsed >= settings.Duration && times.Count >= settings.MinFrames)
                {
                    break;
                }

                // At least one interval is always recorded (each frame is still bounded by the hang timeout).
                if (elapsed >= settings.TimeLimit && times.Count > 0)
                {
                    limited = times.Count < settings.MinFrames;
                    break;
                }
            }

            // Frames still in flight complete without anything queued behind them: not a steady-state interval.
            while (fences.Count > 0)
            {
                fences.WaitOldest();
            }

            return new FrameTimes
            {
                Seconds = [.. times],
                WarmUpFrames = warmFrames,
                WarmUpDuration = warm.Elapsed,
                MeasuredDuration = TimeSpan.FromSeconds(times.Sum()),
                StoppedByTimeLimit = limited,
            };
        }
        finally
        {
            fences.Clear();
        }
    }

    /// <summary>Blocks until every command submitted so far has completed (outside the measured intervals).</summary>
    public static void Finish(GL gl) => gl.Finish();
}

/// <summary>
/// Fences of submitted frames, oldest first. Waiting is done in 50 ms slices so cancellation is observed while the GPU
/// works; a frame that never completes is reported as a driver hang instead of blocking forever.
/// </summary>
internal sealed class FenceQueue
{
    private const uint SyncFlushCommandsBit = 0x1;
    private const ulong WaitSliceNanoseconds = 50_000_000;
    private readonly GL _gl;
    private readonly TimeSpan _timeout;
    private readonly CancellationToken _cancellationToken;
    private readonly Queue<nint> _fences = new();

    public FenceQueue(GL gl, TimeSpan timeout, CancellationToken cancellationToken)
    {
        _gl = gl;
        _timeout = timeout;
        _cancellationToken = cancellationToken;
    }

    public int Count => _fences.Count;

    public void Push()
    {
        _fences.Enqueue(_gl.FenceSync(GLEnum.SyncGpuCommandsComplete, 0u));
        _gl.Flush();
    }

    /// <summary>Waits for the oldest fence and returns the timestamp at which its completion was observed.</summary>
    public long WaitOldest()
    {
        var fence = _fences.Dequeue();
        try
        {
            var start = Stopwatch.GetTimestamp();
            var flags = SyncFlushCommandsBit;
            while (true)
            {
                var status = _gl.ClientWaitSync(fence, flags, WaitSliceNanoseconds);
                if (status is GLEnum.AlreadySignaled or GLEnum.ConditionSatisfied)
                {
                    return Stopwatch.GetTimestamp();
                }

                if (status != GLEnum.TimeoutExpired)
                {
                    throw new GpuWorkloadException($"Waiting for the GPU failed ({status}).");
                }

                _cancellationToken.ThrowIfCancellationRequested();
                if (Stopwatch.GetElapsedTime(start) > _timeout)
                {
                    throw new TimeoutException($"The GPU did not finish a frame within {_timeout.TotalSeconds:F0} s (driver hang, or a workload far beyond this renderer).");
                }

                flags = 0;
            }
        }
        finally
        {
            _gl.DeleteSync(fence);
        }
    }

    public void Clear()
    {
        while (_fences.Count > 0)
        {
            _gl.DeleteSync(_fences.Dequeue());
        }
    }
}
