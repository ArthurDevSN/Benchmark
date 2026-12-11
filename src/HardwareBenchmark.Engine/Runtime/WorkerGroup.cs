using System.Diagnostics;
using System.Runtime.ExceptionServices;

namespace HardwareBenchmark.Engine.Runtime;

/// <summary>
/// Dedicated worker threads released simultaneously by a barrier. Dedicated threads (instead of the thread pool)
/// avoid pool ramp-up artifacts and allow pinning. The measured interval spans from the release of the start
/// barrier to the completion of the slowest worker.
/// </summary>
public sealed class WorkerGroup : IDisposable
{
    private readonly Thread[] _threads;
    private readonly Barrier _barrier;
    private Func<int, ulong>? _work;
    private readonly ulong[] _results;
    private Exception? _error;
    private volatile bool _stopping;
    private bool _disposed;

    public WorkerGroup(int count, bool pinThreads, Action<string>? log = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        Count = count;
        _results = new ulong[count];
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
        var start = Stopwatch.GetTimestamp();
        _barrier.SignalAndWait();
        var end = Stopwatch.GetTimestamp();
        if (_error is { } error)
        {
            ExceptionDispatchInfo.Capture(error).Throw();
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

            try
            {
                _results[index] = _work!(index);
            }
            catch (Exception ex)
            {
                Interlocked.CompareExchange(ref _error, ex, null);
            }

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
