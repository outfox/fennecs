using System.Runtime.ExceptionServices;
using System.Runtime.Versioning;
using fennecs.pools;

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

    /// <summary>
    /// Drops all references, so the pool does not keep user objects alive.
    /// </summary>
    public virtual void Reset()
    {
        CountDown = null!;
        Exception = null;
    }

    protected static void RethrowSegmentFaults(List<Exception>? faults)
    {
        if (faults is null) return;
        if (faults.Count == 1) ExceptionDispatchInfo.Capture(faults[0]).Throw();
        throw new AggregateException(faults);
    }
}

internal static class Workloads
{
    internal static int Concurrency => Math.Max(1, Environment.ProcessorCount - 2);

    /// <summary>
    /// Number of Entities per segment that spreads the work evenly over all workers.
    /// </summary>
    internal static int ChunkSize(int entities) => Math.Max(1, entities / Concurrency);

    /// <summary>
    /// Number of segments that a table needs at the given chunk size.
    /// </summary>
    internal static int Chunks(int count, int chunkSize) => (count + chunkSize - 1) / chunkSize;
}


/// <summary>
/// Distributes the segments of one Job over the thread pool, and waits for them.
/// </summary>
/// <remarks>
/// Each segment gets its own job that starts immediately. If the Query is fragmented into more segments than
/// there are workers, the segments are dealt out to a fixed number of jobs instead, which start on <see cref="Complete"/>.
/// </remarks>
internal struct JobSchedule<W> : IDisposable where W : Workload, new()
{
    private readonly PooledList<W> _jobs = PooledList<W>.Rent();
    private readonly CountdownEvent _countdown = new(1);

    // One more than there are workers, for the rounding remainder of the dense case.
    private readonly int _limit = Workloads.Concurrency + 1;
    private readonly bool _batched;
    private int _segment;


    internal JobSchedule(int segments) => _batched = segments > _limit;


    /// <summary>
    /// Picks the job for the next segment.
    /// </summary>
    /// <returns>true if the job is new: set it up, then <see cref="Submit"/> it. false if it needs only the additional segment.</returns>
    internal bool Next(out W job)
    {
        if (_batched && _jobs.Count == _limit)
        {
            job = _jobs[_segment++ % _limit];
            return false;
        }

        _segment++;
        job = JobPool<W>.Rent();
        job.CountDown = _countdown;
        _jobs.Add(job);
        return true;
    }


    internal readonly void Submit(W job)
    {
        if (!_batched) Start(job);
    }


    private readonly void Start(W job)
    {
        _countdown.AddCount();
        ThreadPool.UnsafeQueueUserWorkItem(job, true);
    }


    /// <summary>
    /// Waits for all jobs to finish.
    /// </summary>
    /// <exception cref="AggregateException">if any of them threw</exception>
    [UnsupportedOSPlatform("browser")]
    internal readonly void Complete()
    {
        if (_batched)
        {
            foreach (var job in _jobs) Start(job);
        }

        _countdown.Signal();
        _countdown.Wait();

        List<Exception>? faults = null;
        foreach (var job in _jobs)
        {
            if (job.Exception is AggregateException aggregate) (faults ??= []).AddRange(aggregate.Flatten().InnerExceptions);
            else if (job.Exception is not null) (faults ??= []).Add(job.Exception);
            job.Reset();
        }
        JobPool<W>.Return(_jobs);

        if (faults is not null) throw new AggregateException(faults);
    }


    public readonly void Dispose()
    {
        _jobs.Dispose();
        _countdown.Dispose();
    }
}
