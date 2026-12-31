// SPDX-License-Identifier: MIT

using System.Collections;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace fennecs;

/// <summary>
/// An Aspect is a self-contained collection of Archetypes within a <see cref="fennecs.World"/> — its own
/// contiguously laid-out component memory universe. Every World has at least one Aspect
/// (<see cref="fennecs.World.Main"/>); additional Aspects share the World's identity space, so the same
/// Entity can have components stored in several Aspects, each laid out independently to
/// combat memory fragmentation.
/// </summary>
public sealed partial class Aspect : IEnumerable<Entity>
{
    /// <summary>
    /// The World this Aspect belongs to. All Aspects of a World share its Entities (identity space).
    /// </summary>
    public World World { get; }

    /// <summary>
    /// The name of this Aspect (unique within its World).
    /// </summary>
    public string Name { get; }


    internal Aspect(World world, string name, int initialCapacity)
    {
        World = world;
        Name = name;
        _meta = new Meta[initialCapacity];

        //Create the "Entity" Archetype, which is also the root of the Archetype Graph.
        Root = GetArchetype(new(Comp<EntityIndex>.Plain.Expression));
    }


    #region State & Storage

    private Meta[] _meta;

    // Archetype for members of this Aspect that have only the EntityIndex column.
    internal readonly Archetype Root;

    private readonly List<Archetype> _archetypes = [];

    private readonly HashSet<Query> _queries = [];
    private readonly Dictionary<Mask, Query> _queryCache = new(Mask.QueryComparer);

    // The Type Graph that maps Signatures to Archetypes.
    private readonly Dictionary<Signature, Archetype> _typeGraph = new();

    // Archetypes with at least one relation to the given Entity Key, for cleanup when that Entity despawns.
    // Entries live as long as their Archetypes: a recycled index makes an emptied Archetype relevant again.
    private readonly Dictionary<Key, List<Archetype>> _archetypesByTarget = new();

    #endregion


    #region Ownership

    /// <summary>
    /// Whether this is its World's <see cref="fennecs.World.Main"/> Aspect.
    /// Every living Entity is a member of Main; other Aspects have lazy membership.
    /// </summary>
    public bool IsMain => ReferenceEquals(World.Main, this);


    /// <summary>
    /// Declares that this Aspect owns (stores) the given Component type.
    /// A type belongs to exactly one Aspect per World; unregistered types live in <see cref="fennecs.World.Main"/>.
    /// Ownership freezes once the type is first used anywhere in the World.
    /// </summary>
    /// <returns>itself (fluent pattern)</returns>
    /// <exception cref="InvalidOperationException">if the type is owned by another Aspect, or already in use</exception>
    public Aspect Owns<T>() where T : notnull
    {
        World.RegisterOwnership(this, LanguageType<T>.Id, typeof(T));
        return this;
    }


    /// <inheritdoc cref="Owns{T}()"/>
    /// <param name="types">Component types owned by (stored in) this Aspect</param>
    public Aspect Owns(params Type[] types)
    {
        foreach (var type in types) World.RegisterOwnership(this, LanguageType.Identify(type), type);
        return this;
    }

    #endregion


    #region Membership

    /// <summary>
    /// The number of Entities that are members of this Aspect.
    /// </summary>
    public int Count => _archetypes.Sum(archetype => archetype.Count);


    /// <summary>
    /// Is the Entity's index a member of this Aspect? (i.e. does it have any Component stored here)
    /// </summary>
    /// <remarks>
    /// This is an occupancy check by index only — callers must validate liveness (generation)
    /// via <see cref="fennecs.World.IsAlive"/> before trusting the index for a stored handle.
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool Contains(Entity entity) => entity.Index < (uint)_meta.Length && _meta[entity.Index].Archetype is not null;


    /// <inheritdoc cref="Contains(Entity)"/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool Contains(Key target) => target.Index < (uint)_meta.Length && _meta[target.Index].Archetype is not null;


    internal void EnsureCapacity(int capacity)
    {
        if (capacity <= _meta.Length) return;
        Array.Resize(ref _meta, (int)BitOperations.RoundUpToPowerOf2((uint)capacity));
    }


    /// <summary>
    /// Adds the Entity to this Aspect, placing it in the Root archetype.
    /// </summary>
    internal void Join(Entity entity)
    {
        _meta[entity.Index] = new(Root, Root.Count);
        Root.EntityStorage.Append(new EntityIndex(entity.Index));
        Root.Invalidate();
    }


    /// <summary>
    /// Removes the Entity's data from this Aspect (if it is a member), and cleans up any
    /// Relations targeting it here. (a Relation can target an Entity that never joined this Aspect)
    /// </summary>
    internal void Despawn(Entity entity)
    {
        if (Contains(entity))
        {
            var (table, row) = _meta[entity.Index];
            table.Delete(row);
            _meta[entity.Index] = default;
        }

        DespawnDependencies(entity);
    }


    /// <summary>
    /// Cleans up Relations targeting the Entity and clears its Meta.
    /// The Entity's rows must have already been removed from this Aspect's Archetypes.
    /// (used by <see cref="fennecs.World.Recycle"/> for bulk despawns)
    /// </summary>
    internal void Forget(Entity entity)
    {
        _meta[entity.Index] = default;
        DespawnDependencies(entity);
    }


    // Requires the Entity's own row to be gone already. It may have shared an Archetype with others that relate to it.
    private void DespawnDependencies(Entity entity)
    {
        var target = entity.Key;
        if (!_archetypesByTarget.TryGetValue(target, out var archetypes)) return;

        // No destination has a relation to this target, so this list stays unchanged while we migrate.
        foreach (var archetype in archetypes)
        {
            if (archetype.IsEmpty) continue;

            var signatureWithoutTarget = archetype.Signature.Except(archetype.Signature.Where(type => type.Key == target));

            // Lazy membership: losing their last owned Components evicts the Entities from this Aspect.
            if (!IsMain && signatureWithoutTarget.Count == 1)
            {
                BulkEvict(archetype);
                continue;
            }

            archetype.Migrate(GetArchetype(signatureWithoutTarget));
        }
    }


    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal ref Meta GetEntityMeta(Entity entity)
    {
        return ref _meta[entity.Index];
    }


    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal ref Meta GetEntityMeta(EntityIndex index)
    {
        return ref _meta[index.Raw];
    }

    #endregion


    #region Archetypes

    internal Archetype GetArchetype(Signature types)
    {
        if (_typeGraph.TryGetValue(types, out var table)) return table;
        table = new(this, types);

        //This could be given to us by the next query update?
        _archetypes.Add(table);

        // TODO: This is a suboptimal lookup (enumerate dictionary)
        // IDEA: Maybe we can keep Queries in a Tree which
        // identifies them just by their Signature root. (?)
        foreach (var query in _queries)
        {
            if (table.Matches(query.MaskBits))
            {
                query.TrackArchetype(table);
            }
        }

        foreach (var type in types)
        {
            // Ownership of a type freezes once it is materialized anywhere in the World.
            World.MarkMaterialized(type);

            if (!type.Key.IsEntity) continue;

            if (!_archetypesByTarget.TryGetValue(type.Key, out var related)) _archetypesByTarget[type.Key] = related = [];

            // An Archetype can have several relations to the same target.
            if (related.Count == 0 || related[^1] != table) related.Add(table);
        }

        _typeGraph.Add(types, table);
        return table;
    }


    /// <summary>
    /// Runs the given Garbage Collection strategies on this Aspect. (see <see cref="fennecs.World.GC"/>)
    /// </summary>
    internal void GC(World.GCAction actions)
    {
        var disposeAll = actions.HasFlag(World.GCAction.DisposeEmptyArchetypes);
        var disposeRelations = actions.HasFlag(World.GCAction.DisposeEmptyRelationArchetypes);
        var compact = actions.HasFlag(World.GCAction.CompactStagnantArchetypes);

        // Backwards, because disposal removes the current Archetype from the list.
        for (var i = _archetypes.Count - 1; i >= 0; i--)
        {
            var archetype = _archetypes[i];

            // The Root archetype is structural (entities join into it) and must never be disposed.
            if (archetype != Root && archetype.IsEmpty
                && (disposeAll || disposeRelations && archetype.Signature.Any(type => type.isRelation)))
            {
                DisposeArchetype(archetype);
                continue;
            }

            if (compact) archetype.Compact();
        }

        if (actions.HasFlag(World.GCAction.CompactMeta)) CompactMeta();
    }


    // Trims the unoccupied tail of the Meta table. It grows back on demand.
    private void CompactMeta()
    {
        var used = _meta.Length;
        while (used > 1 && _meta[used - 1].Archetype is null) used--;

        var size = (int)BitOperations.RoundUpToPowerOf2((uint)used);
        if (size < _meta.Length) Array.Resize(ref _meta, size);
    }


    internal void DisposeArchetype(Archetype archetype)
    {
        Debug.Assert(archetype.IsEmpty, $"{archetype} is not empty?!");
        Debug.Assert(_typeGraph.ContainsKey(archetype.Signature), $"{archetype} is not in type graph?!");

        _typeGraph.Remove(archetype.Signature);

        foreach (var type in archetype.Signature)
        {
            if (!type.Key.IsEntity || !_archetypesByTarget.TryGetValue(type.Key, out var related)) continue;

            related.Remove(archetype);
            if (related.Count == 0) _archetypesByTarget.Remove(type.Key);
        }

        foreach (var query in _queries)
        {
            // TODO: Will require some optimization later.
            query.ForgetArchetype(archetype);
        }

        _archetypes.Remove(archetype);
    }

    #endregion


    #region Queries

    internal IReadOnlySet<Query> Queries => _queries;

    internal int ArchetypeCount => _archetypes.Count;


    internal void AssertOwned(TypeExpression type)
    {
        if (type.TypeId == LanguageType.EntityId) return;
        var owner = World.AspectOf(type);
        if (owner != this)
            throw new InvalidOperationException(
                $"Query on Aspect \"{Name}\" includes {type}, which is stored in Aspect \"{owner.Name}\". " +
                "A Query can only match Component types of a single Aspect.");
    }


    internal Query CompileQuery(Mask mask)
    {
        if (_queryCache.TryGetValue(mask, out var query)) return query;

        var copy = mask.Clone();
        try
        {
            // A Query matches Archetypes of exactly one Aspect; reject types stored elsewhere.
            // (cached queries were already validated when first compiled)
            foreach (var type in copy.HasTypes.Concat(copy.NotTypes).Concat(copy.AnyTypes))
                AssertOwned(type);

            // Create a new query and cache it.
            var maskBits = MaskBits.Of(copy);
            var matchingTables = new SortedSet<Archetype>(_archetypes.Where(table => table.Matches(maskBits)));

            query = new(this, copy, maskBits, matchingTables);

            _queries.Add(query);
            _queryCache.Add(copy, query);
            return query;
        }
        catch
        {
            copy.Dispose();
            throw;
        }
    }


    internal void RemoveQuery(Query query)
    {
        _queries.Remove(query);
        _queryCache.Remove(query.Mask);
    }

    #endregion


    #region IEnumerable

    /// <inheritdoc />
    public IEnumerator<Entity> GetEnumerator()
    {
        return _archetypes.SelectMany(archetype => archetype).GetEnumerator();
    }

    /// <inheritdoc />
    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }

    #endregion


    /// <inheritdoc />
    public override string ToString() => $"Aspect \"{Name}\" of {World.Name}: {ArchetypeCount} Archetypes, {Count} Entities, {_queries.Count} Queries";
}
