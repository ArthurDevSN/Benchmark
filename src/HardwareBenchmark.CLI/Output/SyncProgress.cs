namespace HardwareBenchmark.Cli.Output;

/// <summary>
/// Reports progress synchronously on the calling thread. <see cref="Progress{T}"/> would post to the thread pool
/// (there is no synchronization context in a console app), which can reorder updates.
/// </summary>
internal sealed class SyncProgress<T>(Action<T> handler) : IProgress<T>
{
    private readonly Lock _gate = new();

    public void Report(T value)
    {
        lock (_gate)
        {
            handler(value);
        }
    }
}
