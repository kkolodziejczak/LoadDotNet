namespace LoadDotNet.Core.Running;

/// <summary>A background thread of its own, for work that must not wait for a busy thread pool.</summary>
internal static class DedicatedThread
{
    /// <summary>
    /// Runs <paramref name="body"/> on a new background thread, named for profilers. The task completes when the body
    /// returns, or fails with its exception: nothing is lost on the thread.
    /// </summary>
    public static Task Start(string name, ThreadPriority priority, Action body)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() => RunToCompletion(body, completion)) { IsBackground = true, Name = name, Priority = priority };
        thread.Start();
        return completion.Task;
    }

    private static void RunToCompletion(Action body, TaskCompletionSource completion)
    {
        try
        {
            body();
            completion.SetResult();
        }
        catch (Exception exception)
        {
            completion.SetException(exception);
        }
    }
}
