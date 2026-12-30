using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace fennecs;

/// <summary>
/// Match Expressions
/// </summary>
/// <para>
/// Match's static readonly constants differentiate between Plain Components, Entity-Entity Relations, and Entity-Object Relations.
/// The class offers a set of Wildcards for matching combinations of the above in <see cref="Query">Queries</see>; as opposed to filtering for only a specific target.
/// </para>
public readonly record struct Match
{
    internal Key Value { get; }

    internal Match(Key Value) => this.Value = Value;

    /// <summary>
    /// <para>
    /// Match Expression to match only a specific Relation (Entity-Entity).
    /// </para>
    /// <para>Use it freely in filter expressions. See <see cref="QueryBuilder"/> for how to apply it in queries.</para>
    /// </summary>
    /// <exception cref="ObjectDisposedException">if the Entity was despawned</exception>
    public static Match Relation(Entity other)
    {
        // default(Entity) stands for "no target", which is Plain.
        if (!other.Alive && other != default) ThrowDead(other);
        return new(other.Key);
    }


    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowDead(Entity entity) =>
        throw new ObjectDisposedException(null, $"Cannot match relations to {entity}: "
            + (World.TryGet(entity.WorldTag, out var world) ? world!.DescribeDead(entity) : "its World was disposed."));

    /// <summary>
    /// <para>
    /// Match Expression to match only a specific Object Link (Entity-Object).
    /// </para>
    /// <para>Use it freely in filter expressions. See <see cref="QueryBuilder"/> for how to apply it in queries.</para>
    /// </summary>
    public static Match Link<T>(T link) where T : class => new(Key.Of(link));

    /// <summary>
    /// <para><b>Wildcard match expression for Entity iteration.</b><br/> This matches all types of relations on the given Stream Type: <b>Plain, Entity, and Object</b>.
    /// </para>
    /// <para>This expression is free when applied to a Filter expression, see <see cref="Query"/>.
    /// </para>
    /// <para>Applying this to a Query's Stream Type can result in multiple iterations over Entities if they match multiple Component types. This is due to the Wildcard's nature of matching all Components.</para>
    /// </summary>
    /// <remarks>
    /// <para>⚠️ Using Wildcards can lead to a CROSS JOIN effect, iterating over Entities multiple times for
    /// each matching Component. While querying is efficient, this increases the number of operations per Entity.</para>
    /// <para>This is an intentional feature, and the user is protected by the fact that the default is <see cref="Plain"/>.</para>
    /// <para>This effect is more pronounced in large archetypes with many matching Components, potentially
    /// multiplying the workload significantly. However, for smaller archetypes or simpler tasks, impacts are minimal.</para>
    /// <para>Risks and considerations include:</para>
    /// <ul>
    /// <li>Repeated enumeration: Entities matching a Wildcard are processed multiple times for each matching
    /// Component type combination.</li>
    /// <li>Complex queries: Especially in Archetypes where Entities match multiple Components, multiple Wildcards
    /// can create a cartesian product effect, significantly increasing complexity and workload.</li>
    /// <li>Use Wildcards deliberately and sparingly.</li>
    /// </ul>
    /// </remarks>
    public static Match Any => new(Key.Any); // or prefer default?

    /// <summary>
    /// <b>Wildcard match expression for Entity iteration.</b><br/>Matches any non-plain Components of the given Stream Type, i.e., any with a <see cref="TypeExpression.Match"/>.
    /// <para>This expression is free when applied to a Filter expression, see <see cref="Query"/>.
    /// </para>
    /// <para>Applying this to a Query's Stream Type can result in multiple iterations over Entities if they match multiple Component types. This is due to the Wildcard's nature of matching all Components.</para>
    /// </summary>
    /// <inheritdoc cref="Any"/>
    public static Match Target => new(Key.Target);

    /// <summary>
    /// <para>Wildcard match expression for Entity iteration. <br/>This matches all <b>Entity-Object</b> Links of the given Stream Type.
    /// </para>
    /// <para>Use it freely in filter expressions to match any Component type. See <see cref="QueryBuilder"/> for how to apply it in queries.</para>
    /// <para>This expression is free when applied to a Filter expression, see <see cref="Query"/>.
    /// </para>
    /// <para>Applying this to a Query's Stream Type can result in multiple iterations over Entities if they match multiple Component types. This is due to the Wildcard's nature of matching all Components.</para>
    /// </summary>
    /// <inheritdoc cref="Any"/>
    public static Match Object => new(Key.AnyObject);

    /// <summary>
    /// <para><b>Wildcard match expression for Entity iteration.</b><br/> This matches all <b>Entity-Entity</b> Relations of the given Stream Type.
    /// </para>
    /// <para>This expression is free when applied to a Filter expression, see <see cref="Query"/>.
    /// </para>
    /// <para>Applying this to a Query's Stream Type can result in multiple iterations over Entities if they match multiple component types. This is due to the Wildcard's nature of matching all Components.</para>
    /// </summary>
    /// <inheritdoc cref="Any"/>
    public static Match Entity => new(Key.AnyEntity);


    /// <summary>
    /// <para><b>Inheritance-aware match expression for query filters.</b><br/>
    /// Matches <b>Plain</b> Components of the given type <i>or any type derived from it</i> (base classes
    /// discovered from each Component type's inheritance chain).</para>
    /// <para>Usable in <see cref="QueryBuilder{C1}"/> Has/Not/Any clauses and filters on ordinary streams.
    /// For a Family stream slot, use <c>in</c> in <c>For</c> or enumerate. Other slots can use
    /// <c>ref</c>. Each matching component gets a visit. Job, Raw, Blit and filtered views throw.</para>
    /// </summary>
    public static Match Family => new(Key.Family);


    /// <summary>
    /// <para><b>Plain Component match expression for Entity iteration.</b><br/> This matches only <b>Plain</b> Components of the given Stream Type.
    /// </para>
    /// <para>This expression is free when applied to a Filter expression, see <see cref="Query"/>.
    /// </para>
    /// <para>This expression does not result in multiple enumerations because it's not technically a Wildcard - there can only be one plain Component per type on an Entity.</para>
    /// </summary>
    /// <inheritdoc cref="Plain"/>
    public static Match Plain => new(Key.Plain);


    /// <summary>
    /// <para>Implicitly convert an <see cref="Entity"/> to a <see cref="Match"/> for use in filter expressions.</para>
    /// </summary>
    /// <remarks>
    /// <c>default(Entity)</c> converts to <see cref="Plain"/>. A despawned Entity does not convert: the expression
    /// has no generation, so it would match relations to whichever Entity reuses the index.
    /// </remarks>
    /// <exception cref="ObjectDisposedException">if the Entity was despawned</exception>
    public static implicit operator Match(Entity value) => Relation(value);

    //TODO Maybe not even needed...
    internal bool IsWildcard => Value.IsWildcard;
    internal bool IsEntity => Value.IsEntity;
    internal bool IsObject => Value.IsObject;


    /// <inheritdoc/>
    public override string ToString() => Value.ToString();
}
