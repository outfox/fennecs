using System.Runtime.ExceptionServices;

namespace fennecs;

/// <summary>
/// A pooled unit of parallel work. Guarantees the countdown is signaled even when the
/// workload's delegates throw; the caller collects <see cref="Exception"/> after waiting.
/// </summary>
internal abstract class Workload : IThreadPoolWorkItem
{
    public CountdownEvent CountDown = null!;
    public Exception? Exception;

    public void Execute()
    {
        try
        {
            Run();
        }
        catch (Exception exception)
        {
            Exception = exception;
        }
        finally
        {
            CountDown.Signal();
        }
    }

    protected abstract void Run();

    protected static void RethrowSegmentFaults(List<Exception>? faults)
    {
        if (faults is null) return;
        if (faults.Count == 1) ExceptionDispatchInfo.Capture(faults[0]).Throw();
        throw new AggregateException(faults);
    }
}

internal static class Workloads
{
    /// <summary>
    /// Collects and clears any Exceptions the workloads captured. (call before returning them to their pool)
    /// </summary>
    public static void CollectFaults<W>(ref List<Exception>? faults, pools.PooledList<W> jobs) where W : Workload
    {
        foreach (var job in jobs)
        {
            if (job.Exception is null) continue;
            if (job.Exception is AggregateException aggregate)
            {
                (faults ??= []).AddRange(aggregate.Flatten().InnerExceptions);
            }
            else
            {
                (faults ??= []).Add(job.Exception);
            }
            job.Exception = null;
        }
    }

    /// <summary>
    /// Throws an <see cref="AggregateException"/> if any workloads faulted.
    /// </summary>
    public static void Rethrow(List<Exception>? faults)
    {
        if (faults is not null) throw new AggregateException(faults);
    }
}
