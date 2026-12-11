using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using HardwareBenchmark.Engine.Abstractions;
using HardwareBenchmark.Engine.Runtime;

namespace HardwareBenchmark.Engine.Stress;

/// <summary>
/// Stress workload executed by dedicated worker threads. Each worker owns its data (allocated on its own thread)
/// and publishes completed repetitions and detected errors through cache-line isolated counters, so sampling the
/// counters never disturbs the workers.
/// </summary>
public abstract class ThreadedStressWorkload : IStressWorkload
{
    private readonly Counter[] _counters;
    private readonly double[] _workPerRepetition;
    private readonly Thread[] _threads;
    private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly bool _pinThreads;
    private readonly Action<string>? _log;
    private CountdownEvent? _ready;
    private CancellationToken _token;
    private Exception? _failure;
    private int _running;
    private int _started;

    protected ThreadedStressWorkload(int threads, bool pinThreads, Action<string>? log)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(threads, 1);
        Threads = threads;
        _pinThreads = pinThreads;
        _log = log;
        _counters = new Counter[threads];
        _workPerRepetition = new double[threads];
        _threads = new Thread[threads];
    }

    public abstract StressComponent Component { get; }
    public abstract string Name { get; }
    public abstract string Unit { get; }
    public abstract string ErrorDescription { get; }
    public int Threads { get; }
    public abstract IReadOnlyDictionary<string, string> Info { get; }
    public virtual IReadOnlyList<string> Warnings => [];
    public Task Completion => _completion.Task;

    public void Start(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
        {
            throw new InvalidOperationException("The workload was already started.");
        }

        _token = cancellationToken;
        _ready = new CountdownEvent(Threads);
        _running = Threads;
        for (var i = 0; i < Threads; i++)
        {
            var index = i;
            _threads[i] = new Thread(() => WorkerMain(index))
            {
                IsBackground = true,
                Name = $"hb-stress-{Component.ToString().ToLowerInvariant()}-{index}",
                Priority = ThreadPriority.Normal,
            };
            _threads[i].Start();
        }

        // Preparation (allocation, first touch, reference results) happens before the workload counts as started.
        WaitHandle.WaitAny([_ready.WaitHandle, cancellationToken.WaitHandle]);
        if (Volatile.Read(ref _failure) is { } failure)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    public StressCounters ReadCounters()
    {
        double work = 0;
        long errors = 0;
        for (var i = 0; i < _counters.Length; i++)
        {
            work += Interlocked.Read(ref _counters[i].Repetitions) * _workPerRepetition[i];
            errors += Interlocked.Read(ref _counters[i].Errors);
        }

        return new StressCounters(work, errors);
    }

    /// <summary>Runs on worker <paramref name="index"/>: prepares, calls <see cref="WorkerContext.SignalReady"/>, then loops until cancelled.</summary>
    protected abstract void RunWorker(WorkerContext context);

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (!disposing)
        {
            return;
        }

        if (Volatile.Read(ref _started) != 0)
        {
            foreach (var thread in _threads)
            {
                // Workers observe cancellation between repetitions (milliseconds); never abandon a running worker.
                thread?.Join();
            }
        }

        _ready?.Dispose();
    }

    private void WorkerMain(int index)
    {
        var context = new WorkerContext(this, index, _token);
        try
        {
            if (_pinThreads)
            {
                ThreadAffinity.TryPinCurrentThread(index);
            }

            RunWorker(context);
        }
        catch (OperationCanceledException) when (_token.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Interlocked.CompareExchange(ref _failure, ex, null);
            _log?.Invoke($"{Name}: worker {index} failed: {ex.Message}");
        }
        finally
        {
            if (!context.IsReady)
            {
                context.SignalReady();
            }

            if (Interlocked.Decrement(ref _running) == 0)
            {
                if (_failure is { } failure)
                {
                    _completion.TrySetException(failure);
                }
                else
                {
                    _completion.TrySetResult();
                }
            }
        }
    }

    /// <summary>Per-worker handle given to <see cref="RunWorker"/>.</summary>
    protected sealed class WorkerContext
    {
        private readonly ThreadedStressWorkload _owner;

        internal WorkerContext(ThreadedStressWorkload owner, int index, CancellationToken token)
        {
            _owner = owner;
            Index = index;
            Token = token;
        }

        public int Index { get; }
        public CancellationToken Token { get; }
        public bool IsReady { get; private set; }
        public bool IsStopping => Token.IsCancellationRequested || Volatile.Read(ref _owner._failure) is not null;

        /// <summary>Declares the work of one repetition (in <see cref="IStressWorkload.Unit"/>·s) and that the worker is ready.</summary>
        public void SignalReady(double workPerRepetition = 0)
        {
            if (IsReady)
            {
                return;
            }

            _owner._workPerRepetition[Index] = workPerRepetition;
            IsReady = true;
            _owner._ready!.Signal();
        }

        /// <summary>One repetition finished with <paramref name="errors"/> errors.</summary>
        public void Completed(long errors)
        {
            Interlocked.Increment(ref _owner._counters[Index].Repetitions);
            AddErrors(errors);
        }

        /// <summary>Partial progress, for workers whose repetitions are long: <paramref name="repetitions"/> work units finished.</summary>
        public void AddWork(long repetitions)
        {
            if (repetitions != 0)
            {
                Interlocked.Add(ref _owner._counters[Index].Repetitions, repetitions);
            }
        }

        public void AddErrors(long errors)
        {
            if (errors != 0)
            {
                Interlocked.Add(ref _owner._counters[Index].Errors, errors);
            }
        }
    }

    /// <summary>Counters of one worker, alone in a 128-byte block (no false sharing, adjacent-line prefetch included).</summary>
    [StructLayout(LayoutKind.Explicit, Size = 128)]
    private struct Counter
    {
        [FieldOffset(64)]
        public long Repetitions;

        [FieldOffset(72)]
        public long Errors;
    }
}
