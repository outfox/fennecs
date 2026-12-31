using System.Buffers;
using System.Collections;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;

using fennecs.pools;

namespace fennecs;

/// <summary>
/// A fennecs.World contains Entities, their Components, compiled Queries, and manages the lifecycles of these objects.
/// </summary>
public partial class World : IDisposable, IEnumerable<Entity>, IAspect
{
    /// <summary>
    /// The World this IAspect surface belongs to: itself.
    /// (Worlds delegate their query surface to their <see cref="Main"/> Aspect,
    /// resolving other Aspects from the queried Component types.)
    /// </summary>
    World IAspect.World => this;


    #region Config
    /// <summary>
    /// Optional name for the World.
    /// </summary>
    public string Name { get; init; }

    /// <summary>
    /// Flags denoting this World's Garbage Collection Strategy: what <see cref="GC"/> cleans up,
    /// and which events invoke it automatically.
    /// </summary>
    public GCAction GCBehaviour { get; init; } = GCAction.DefaultBeta;
    #endregion

    /// <summary>
    /// Flags to compose Garbage Collection Strategies.
    /// </summary>
    [Flags]
    public enum GCAction
    {
        /// <summary>
        /// Default GC Strategy for the beta phase.
        /// </summary>
        DefaultBeta = ManualOnly | CompactStagnantArchetypes | DisposeEmptyRelationArchetypes | DisposeEmptyArchetypes,

        /// <summary>
        /// Do nothing.
        /// </summary>
        Nothing = 0,
        /// <summary>
        /// Shrink the storage of Archetypes to fit their contents when invoked.
        /// </summary>
        CompactStagnantArchetypes = 1,
        /// <summary>
        /// Dispose of empty Relation Archetypes when invoked.
        /// </summary>
        DisposeEmptyRelationArchetypes = 2,
        /// <summary>
        /// Dispose of empty Archetypes when invoked.
        /// </summary>
        DisposeEmptyArchetypes = 4,
        /// <summary>
        /// Compact the Meta Table when invoked.
        /// </summary>
        CompactMeta = 8,

        /// <summary>
        /// No Automatic GC, call World.GC() manually.
        /// </summary>
        ManualOnly = 0,
        /// <summary>
        /// Invoke GC each time the World has caught up with deferred operations.
        /// </summary>
        InvokeOnWorldCatchup = 128,
        /// <summary>
        /// Invoke GC on every single Entity Despawn. (Despawns deferred by a lock count towards <see cref="InvokeOnWorldCatchup"/>)
        /// </summary>
        InvokeOnSingleDespawn = 256,
        /// <summary>
        /// Invoke GC on Entity Bulk Despawn (<c>Despawn</c> and <c>Truncate</c> on Queries and Streams)
        /// </summary>
        InvokeOnBulkDespawn = 512,
    }
    #region Query

    /// <summary>
    /// Universal Query, matching all Entities in the World.
    /// </summary>
    public Query All
    {
        get
        {
            using var mask = MaskPool.Rent();
            mask.Has(TypeExpression.Of<EntityIndex>(Match.Plain));
            return CompileQuery(mask);
        }
    }

    #endregion

    #region Entity Spawn, Liveness, and Despawn

    /// <summary>
    /// Spawns an Entity in this World. A reused index carries a new generation
    /// so that handles to the previous Entity stay invalid.
    /// </summary>
    /// <remarks>
    /// Safe to call while the World is locked, including from <c>Job</c> workers. The handle is alive immediately.
    /// Queries match the Entity once the last lock is released.
    /// </remarks>
    /// <returns>The new Entity handle.</returns>
    public Entity Spawn() => NewEntity();


    /// <summary>
    /// Creates a reusable Entity template: an <see cref="EntityTemplate"/> pre-configured with
    /// Components, able to spawn any number of identical Entities directly into their final Archetype.
    /// </summary>
    public EntityTemplate Template() => new(this);


    /// <inheritdoc cref="Template"/>
    [Obsolete("Renamed to World.Template(). Use that instead.")]
    public EntityTemplate Entity() => Template();


    /// <summary>
    /// Spawns a number of pre-configured Entities
    /// </summary>
    /// <remarks>
    /// It's more comfortable to spawn via <see cref="EntityTemplate"/>, from <c>world.Template()</c>
    /// </remarks>
    /// <param name="components">TypeExpressions and boxed objects to spawn</param>
    /// <param name="count">number of Entities to spawn</param>
    /// <param name="values">Component values</param>
    internal void Spawn(int count, IReadOnlyList<TypeExpression> components, IReadOnlyList<object> values)
    {
        if (count <= 0) return;

        var rented = ArrayPool<Entity>.Shared.Rent(count);
        Spawn(rented.AsSpan(0, count), components, values);
        ArrayPool<Entity>.Shared.Return(rented);
    }


    /// <summary>
    /// Spawns one pre-configured Entity per element of <paramref name="destination"/>,
    /// writing the minted handles into the span.
    /// </summary>
    /// <param name="destination">receives the minted handles</param>
    /// <param name="components">TypeExpressions of the Components to spawn with</param>
    /// <param name="values">boxed values of these Components, shared by the whole wave</param>
    /// <param name="fill">writes per-Entity values once the wave is in its Archetypes. Only needed if the World is locked,
    /// otherwise the wave is ready when this method returns.</param>
    internal void Spawn(Span<Entity> destination, IReadOnlyList<TypeExpression> components, IReadOnlyList<object> values, Action<Entity[]>? fill = null)
    {
        // Covers the EntityTemplate path, which bypasses AddComponent.
        foreach (var component in components) AssertSameWorld(component);

        if (destination.IsEmpty) return;

        if (Mode == WorldMode.Deferred)
        {
            lock (_entityPool) _entityPool.Spawn(destination);

            // The Template may change or be disposed before the World catches up, so this needs copies.
            var wave = new DeferredWave(destination.ToArray(), [.. components], [.. values], fill);
            _deferredOperations.Enqueue(new DeferredOperation { Opcode = Opcode.Spawn, Data = wave });
            return;
        }

        foreach (var component in components) AssertTargetExists(component);

        _entityPool.Spawn(destination);
        Settle(destination, components, values);
    }


    /// <summary>
    /// Places minted Entities into their final Archetypes. They occupy contiguous rows in each of them.
    /// </summary>
    private void Settle(ReadOnlySpan<Entity> wave, IReadOnlyList<TypeExpression> components, IReadOnlyList<object> values)
    {
        if (_aspects.Count == 1)
        {
            Settle(Main, wave, components, values);
            return;
        }

        // Group the configured components by their owning Aspect.
        var groups = new Dictionary<Aspect, (List<TypeExpression> components, List<object> values)>();
        for (var i = 0; i < components.Count; i++)
        {
            var owner = AspectOf(components[i]);
            if (!groups.TryGetValue(owner, out var group))
            {
                group = ([], []);
                groups[owner] = group;
            }
            group.components.Add(components[i]);
            group.values.Add(values[i]);
        }

        // Main always receives the Entities, at minimum into its Root archetype.
        if (!groups.ContainsKey(Main)) groups[Main] = ([], []);

        foreach (var aspect in _aspects)
        {
            if (groups.TryGetValue(aspect, out var group)) Settle(aspect, wave, group.components, group.values);
        }
    }


    private void Settle(Aspect aspect, ReadOnlySpan<Entity> wave, IReadOnlyList<TypeExpression> components, IReadOnlyList<object> values)
    {
        var signature = new Signature(components.ToImmutableSortedSet()).Add(Comp<EntityIndex>.Plain.Expression);
        aspect.EnsureCapacity(_entityPool.Created + 1);
        aspect.GetArchetype(signature).SpawnWith(wave, components, values);
    }


    /// <summary>
    /// Despawn (destroy) an Entity from this World.
    /// </summary>
    /// <param name="entity">the Entity to despawn.</param>
    public void Despawn(Entity entity) => DespawnImpl(entity);


    /// <summary>
    /// Checks if the entity is alive (was not despawned).
    /// </summary>
    /// <param name="entity">an Entity</param>
    /// <returns>true if the Entity is Alive, false if it was previously Despawned</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool IsAlive(Entity entity) => _entityPool.IsAlive(entity);


    /// <summary>
    /// The number of living Entities in the World.
    /// </summary>
    public int Count => _entityPool.Count;

    /// <summary>
    /// All Queries that exist in this World.
    /// </summary>
    public IReadOnlySet<Query> Queries
    {
        get
        {
            if (_aspects.Count == 1) return Main.Queries;

            var queries = new HashSet<Query>();
            foreach (var aspect in _aspects) queries.UnionWith(aspect.Queries);
            return queries;
        }
    }

    #endregion


    #region Bulk Operations

    /// <summary>
    /// Despawn (destroy) all Entities matching a given Type and Match Expression.
    /// </summary>
    /// <typeparam name="T">any Component type</typeparam>
    /// <param name="match">default <see cref="Match.Plain"/>.<br/>Can alternatively be one
    /// of <see cref="Match.Any"/>, <see cref="Match.Target"/>, or <see cref="Match.Object"/>, <see cref="Match.Entity"/>
    /// </param>
    public void DespawnAllWith<T>(Match match = default)
    {
        var query = Query<EntityIndex>().Has<T>(match).Stream();
        query.Raw(delegate (Memory<EntityIndex> entities)
        {
            foreach (var index in entities.Span) DespawnImpl(EntityFor(index));
        });
    }


    /// <summary>
    /// Bulk Recycle Entities from a World.
    /// </summary>
    /// <remarks>
    /// The Entities' rows must be gone from ALL Archetypes of the source Aspect that the caller wants to
    /// remove Entities from. (see <see cref="Archetype.Take"/>)
    /// Other Aspects still evict the Entities' rows normally.
    /// </remarks>
    /// <param name="source">the Aspect that the Entities' rows were removed from</param>
    /// <param name="indices">the entities to despawn (remove)</param>
    internal void Recycle(Aspect source, List<EntityIndex> indices)
    {
        foreach (var index in indices)
        {
            var entity = EntityFor(index);
            foreach (var aspect in _aspects)
            {
                // The source Aspect already removed its own rows.
                if (aspect == source) aspect.Forget(entity);
                else aspect.Despawn(entity);
            }
            _entityPool.Recycle(entity);
        }

        CollectGarbage(GCAction.InvokeOnBulkDespawn);
    }

    #endregion


    #region Lifecycle & Locking

    /// <summary>
    /// Create a new World.
    /// </summary>
    /// <param name="initialCapacity">initial Entity capacity to reserve. The world will grow automatically.</param>
    public World(int initialCapacity = 4096)
    {
        Name = nameof(World);

        ClaimTag();

        _initialCapacity = initialCapacity;
        _entityPool = new(Tag, initialCapacity);

        Main = new(this, "main", initialCapacity);
        _aspects.Add(Main);
    }


    /// <summary>
    /// Runs the World's Garbage Collection, cleaning up what <see cref="GCBehaviour"/> specifies.
    /// </summary>
    /// <exception cref="InvalidOperationException">if the World is locked</exception>
    public void GC()
    {
        if (Mode != WorldMode.Immediate) throw new InvalidOperationException("Cannot run GC while in Deferred mode.");

        foreach (var aspect in _aspects) aspect.GC(GCBehaviour);
    }


    // Automatic GC, if configured for the event.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void CollectGarbage(GCAction trigger)
    {
        if ((GCBehaviour & trigger) != 0 && Mode == WorldMode.Immediate) GC();
    }


    /// <summary>
    /// Disposes of the World, releasing its tag in the process-wide registry.
    /// Stored Entities of a disposed World can no longer resolve it (and are no longer Alive).
    /// </summary>
    public void Dispose()
    {
        //TODO: Dispose all Object Links, Queries, etc.?
        ReleaseTag();
    }


    /// <summary>
    /// Locks the World (setting into a Deferred mode) for the scope of the returned WorldLock.
    /// Multiple Locks can be taken out, and all structural Operations on Entities will be queued,
    /// and executed once the last Lock is released. 
    /// </summary>
    /// <exception cref="InvalidOperationException"></exception>
    public WorldLock Lock() => new(this);

    #endregion

    #region IEnumerable

    /// <inheritdoc />
    public IEnumerator<Entity> GetEnumerator()
    {
        return Main.GetEnumerator();
    }

    /// <inheritdoc />
    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }

    #endregion

    #region Debug Tools

    /// <inheritdoc />
    public override string ToString()
    {
        return DebugString();
    }

    /// <inheritdoc cref="ToString"/>
    public string DebugString()
    {
        var sb = new StringBuilder("World:");
        sb.AppendLine();
        sb.AppendLine($" {_aspects.Sum(aspect => aspect.ArchetypeCount)} Archetypes");
        sb.AppendLine($" {Count} Entities");
        sb.AppendLine($" {_aspects.Sum(aspect => aspect.Queries.Count)} Queries");
        sb.AppendLine($"{nameof(WorldMode)}.{Mode}");
        return sb.ToString();
    }

    #endregion
}
