using System.Runtime.ExceptionServices;

namespace HardwareBenchmark.Engine.Gpu;

/// <summary>
/// OpenGL contexts belong to one thread at a time: every GPU workload runs on its own dedicated thread, creates its
/// context there and destroys it there before the thread ends.
/// </summary>
internal static class GpuThread
{
    public static Task<T> RunAsync<T>(string name, Func<T> body)
    {
        ArgumentNullException.ThrowIfNull(body);
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                completion.TrySetResult(body());
            }
            catch (OperationCanceledException ex)
            {
                completion.TrySetCanceled(ex.CancellationToken);
            }
            catch (Exception ex)
            {
                completion.TrySetException(ex);
            }
        })
        {
            IsBackground = true,
            Name = name,
        };
        thread.Start();
        return completion.Task;
    }

    /// <summary>
    /// Runs <paramref name="body"/> on a dedicated thread and waits at most <paramref name="timeout"/>. A driver that
    /// hangs cannot be interrupted: the (background) thread is abandoned and <see cref="TimeoutException"/> is thrown.
    /// </summary>
    public static T Run<T>(string name, Func<T> body, TimeSpan timeout)
    {
        var task = RunAsync(name, body);
        try
        {
            if (!task.Wait(timeout))
            {
                throw new TimeoutException($"The graphics driver did not answer within {timeout.TotalSeconds:F0} s.");
            }
        }
        catch (AggregateException ex) when (ex.InnerExceptions.Count == 1)
        {
            ExceptionDispatchInfo.Capture(ex.InnerExceptions[0]).Throw();
        }

        return task.Result;
    }
}
