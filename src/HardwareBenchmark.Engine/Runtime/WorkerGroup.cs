using System.Diagnostics;
using System.Runtime.ExceptionServices;

namespace HardwareBenchmark.Engine.Runtime;

/// <summary>
/// Dedicated worker threads released simultaneously by a barrier. Dedicated threads (instead of the thread pool)
/// avoid pool ramp-up artifacts and allow pinning. The measured interval spans from the start of the first worker to
/// the end of the slowest one, timed by the workers themselves: the calling thread can be descheduled while the
/// workers run, so timestamps taken by it around the barriers could miss part of the work.
/// </summary>
public sealed class WorkerGroup : IDisposable
{
    private readonly Thread[] _threads;
    private readonly Barrier _barrier;
    private Func<int, ulong>? _work;
    private readonly ulong[] _results;
    private readonly long[] _starts;
    private readonly long[] _ends;
    private Exception? _error;
    private volatile bool _stopping;
    private bool _disposed;

    public WorkerGroup(int count, bool pinThreads, Action<string>? log = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        Count = count;
        _results = new ulong[count];
        _starts = new long[count];
        _ends = new long[count];
        _barrier = new Barrier(count + 1);
        _threads = new Thread[count];
        var pinnedCount = 0;
        for (var i = 0; i < count; i++)
        {
            var index = i;
            _threads[i] = new Thread(() =>
            {
                if (pinThreads && ThreadAffinity.TryPinCurrentThread(index))
                {
                    Interlocked.Increment(ref pinnedCount);
                }

                Loop(index);
            })
            {
                IsBackground = true,
                Name = $"hb-worker-{index}",
                Priority = ThreadPriority.Normal,
            };
            _threads[i].Start();
        }

        // Wait for start-up so that pinning results are known.
        Run(_ => 0);
        PinnedThreads = pinnedCount;
        if (pinThreads && pinnedCount < count)
        {
            log?.Invoke($"Thread affinity applied to {pinnedCount}/{count} workers (platform limitation).");
        }
    }

    public int Count { get; }

    public int PinnedThreads { get; }

    public IReadOnlyList<ulong> Results => _results;

    /// <summary>Runs <paramref name="work"/> on every worker and returns the elapsed <see cref="Stopwatch"/> ticks.</summary>
    public long Run(Func<int, ulong> work)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _work = work;
        _error = null;
        _barrier.SignalAndWait();
        _barrier.SignalAndWait();
        if (_error is { } error)
        {
            ExceptionDispatchInfo.Capture(error).Throw();
        }

        // The barriers order these reads after the workers' writes.
        var start = _starts[0];
        var end = _ends[0];
        for (var i = 1; i < Count; i++)
        {
            start = Math.Min(start, _starts[i]);
            end = Math.Max(end, _ends[i]);
        }

        return end - start;
    }

    private void Loop(int index)
    {
        while (true)
        {
            _barrier.SignalAndWait();
            if (_stopping)
            {
                return;
            }

            _starts[index] = Stopwatch.GetTimestamp();
            try
            {
                _results[index] = _work!(index);
            }
            catch (Exception ex)
            {
                Interlocked.CompareExchange(ref _error, ex, null);
            }

            _ends[index] = Stopwatch.GetTimestamp();
            _barrier.SignalAndWait();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _stopping = true;
        _barrier.SignalAndWait();
        foreach (var thread in _threads)
        {
            thread.Join();
        }

        _barrier.Dispose();
    }
}
