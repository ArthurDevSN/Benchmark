using System.Diagnostics;
using HardwareBenchmark.Engine.Runtime;

namespace HardwareBenchmark.EngineTests.Runtime;

/// <summary>Tests that load every CPU run alone, so that they do not slow down the timing of other tests.</summary>
[CollectionDefinition("cpu-load", DisableParallelization = true)]
public sealed class CpuLoadCollection;

[Collection("cpu-load")]
public sealed class WorkerGroupTests
{
    /// <summary>
    /// Regression: the interval used to be timed by the calling thread around the barriers. When that thread was
    /// descheduled right after releasing the workers, the interval missed part of the work; during the warm-up this
    /// made the engine plan millions of repetitions and the measurement never ended.
    /// </summary>
    [Fact]
    public void Run_IsNeverShorterThanTheWork_EvenWhenTheCallerIsDescheduled()
    {
        using var load = new CpuLoad(Environment.ProcessorCount * 2);
        using var group = new WorkerGroup(2, pinThreads: false);
        var worked = new long[group.Count];
        for (var i = 0; i < 300; i++)
        {
            var ticks = group.Run(w =>
            {
                var start = Stopwatch.GetTimestamp();
                Spin(TimeSpan.FromMilliseconds(0.5));
                worked[w] = Stopwatch.GetTimestamp() - start;
                return 0;
            });

            Assert.True(ticks >= worked.Max(), $"Run {i}: {ticks} ticks reported for work that took {worked.Max()} ticks.");
        }
    }

    [Fact]
    public void Run_SpansFromTheFirstWorkerStartToTheLastWorkerEnd()
    {
        using var group = new WorkerGroup(3, pinThreads: false);
        var ticks = group.Run(w =>
        {
            Spin(TimeSpan.FromMilliseconds(10 * (w + 1)));
            return (ulong)w;
        });

        Assert.InRange(Stopwatch.GetElapsedTime(0, ticks).TotalMilliseconds, 30, 1000);
        Assert.Equal([0UL, 1UL, 2UL], group.Results);
    }

    [Fact]
    public void Run_RethrowsTheErrorOfAWorker_AndTheGroupStaysUsable()
    {
        using var group = new WorkerGroup(2, pinThreads: false);
        var error = Assert.Throws<InvalidOperationException>(() => group.Run(w => w == 1 ? throw new InvalidOperationException("worker 1") : 0UL));
        Assert.Equal("worker 1", error.Message);

        group.Run(w => (ulong)w + 10);
        Assert.Equal([10UL, 11UL], group.Results);
    }

    private static void Spin(TimeSpan duration)
    {
        var end = Stopwatch.GetTimestamp() + (long)(duration.TotalSeconds * Stopwatch.Frequency);
        while (Stopwatch.GetTimestamp() < end)
        {
            Thread.SpinWait(20);
        }
    }

    /// <summary>Busy threads that oversubscribe the CPUs until disposed.</summary>
    private sealed class CpuLoad : IDisposable
    {
        private readonly Thread[] _threads;
        private volatile bool _stop;

        public CpuLoad(int threads)
        {
            _threads = new Thread[threads];
            for (var i = 0; i < threads; i++)
            {
                _threads[i] = new Thread(() =>
                {
                    while (!_stop)
                    {
                        Thread.SpinWait(1000);
                    }
                })
                {
                    IsBackground = true,
                    Name = $"cpu-load-{i}",
                };
                _threads[i].Start();
            }
        }

        public void Dispose()
        {
            _stop = true;
            foreach (var thread in _threads)
            {
                thread.Join();
            }
        }
    }
}
