using System.Collections.Concurrent;

namespace fennecs;

public partial class World
{
    #region State & Storage
    private readonly ConcurrentQueue<DeferredOperation> _deferredOperations = new();
    #endregion


    #region Locking & Deferred Operations
    /// <summary>
    /// Locks the World (setting into a Deferred mode) for the scope of the returned WorldLock.
    /// Used internally during the execution of Query runners.
    /// Can be used to "freeze" a World, deferring structural changes to it until the lock is released.
    /// </summary>
    public struct WorldLock : IDisposable
    {
        private World _world;

        internal WorldLock(World world)
        {
            _world = world;
            _world.Mode = WorldMode.Deferred;
            Interlocked.Increment(ref _world._locks);
        }


        /// <summary>
        /// Releases the lock, allowing deferred operations to be executed.
        /// </summary>
        /// <remarks>
        /// The execution is immediate if this is the last lock to be released.
        /// The world first moves from <see cref="WorldMode.Deferred"/> to <see cref="WorldMode.CatchUp"/> 
        /// and finally returns to <see cref="WorldMode.Immediate"/> after all <see cref="DeferredOperation"/> have been executed.
        /// </remarks>
        /// <inheritdoc />
        public void Dispose()
        {
            _world.Unlock();
            _world = null!;
        }
    }


    // A failing operation must not keep the others from running, or they would surface at the next unlock.
    private void CatchUp(ConcurrentQueue<DeferredOperation> operations, ref List<Exception>? faults)
    {
        while (operations.TryDequeue(out var op))
        {
            try
            {
                Apply(op);
            }
            catch (Exception exception)
            {
                (faults ??= []).Add(exception);
            }
        }
    }


    private void Apply(in DeferredOperation op)
    {
        switch (op.Opcode)
        {
            case Opcode.Join:
                Join(op.Entity);
                break;

            case Opcode.Spawn:
                Apply((DeferredWave)op.Data);
                break;

            case Opcode.Add:
                AddComponent(op.Entity, op.TypeExpression, op.Data);
                break;

            case Opcode.Remove:
                RemoveComponent(op.Entity, op.TypeExpression, op.RemoveMode);
                break;

            case Opcode.Despawn:
                DespawnImpl(op.Entity);
                break;

            case Opcode.Batch:
                Commit((Batch)op.Data);
                break;
        }
    }


    private void Apply(DeferredWave wave)
    {
        try
        {
            foreach (var component in wave.Components) AssertTargetExists(component);
        }
        catch
        {
            // Their handles are out there already. Without a place to live, they have to go.
            foreach (var entity in wave.Entities) _entityPool.Recycle(entity);
            throw;
        }

        Settle(wave.Entities, wave.Components, wave.Values);
        wave.Fill?.Invoke(wave.Entities);
    }


    /// <summary>
    /// Entities spawned from a template while the World was locked.
    /// </summary>
    private sealed record DeferredWave(Entity[] Entities, TypeExpression[] Components, object[] Values, Action<Entity[]>? Fill);


    internal struct DeferredOperation
    {
        internal required Opcode Opcode;
        internal TypeExpression TypeExpression;
        internal Entity Entity;
        internal object Data;
        internal RemoveConflict RemoveMode;
    }


    internal enum Opcode
    {
        // Entity operations
        Join,
        Spawn,
        Add,
        Remove,
        Despawn,

        // Archetype operations
        Batch,
    }
    #endregion
}
