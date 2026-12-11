namespace HardwareBenchmark.Application.Benchmarking;

/// <summary>
/// Allows one measurement (benchmark or stress test) at a time in the process: concurrent runs would measure each
/// other.
/// </summary>
public sealed class ExecutionGate
{
    private int _busy;

    public bool IsBusy => Volatile.Read(ref _busy) != 0;

    public IDisposable Enter(string activity)
    {
        if (Interlocked.Exchange(ref _busy, 1) != 0)
        {
            throw new InvalidOperationException($"Cannot start {activity}: another benchmark or stress test is running.");
        }

        return new Releaser(this);
    }

    private sealed class Releaser(ExecutionGate gate) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                Volatile.Write(ref gate._busy, 0);
            }
        }
    }
}
