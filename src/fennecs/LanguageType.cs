global using TypeID = short;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace fennecs;

[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods)]
internal class LanguageType
{
    /// <summary>
    /// TypeId of the entity column type present in every Archetype. (reserved)
    /// </summary>
    internal const TypeID EntityId = 1;

    /// <summary>
    /// Highest assignable TypeId. TypeIds occupy 12 bits of a <see cref="TypeExpression"/>;
    /// 0 (None), 1 (<see cref="EntityId"/>), and 0xFFF (<see cref="AnyId"/>) are reserved.
    /// </summary>
    internal const TypeID MaxTypeId = 0xFFE;

    /// <summary>
    /// Reserved TypeId for future Wildcards / the exhaustion sentinel.
    /// </summary>
    internal const TypeID AnyId = 0xFFF;


    protected internal static Type Resolve(TypeID typeId) =>
        Types[typeId] ?? throw new KeyNotFoundException($"Unregistered TypeID {typeId}.");

    // Shared ID counter
    protected static TypeID Counter;

    protected static readonly Type?[] Types = new Type?[AnyId + 1];
    protected static readonly ConcurrentDictionary<Type, TypeID> Ids = new();

    protected static readonly Lock RegistryLock = new();

    // Side-table of base classes per TypeId, nearest first; null = none.
    // Feeds Match.Family (inheritance-aware) matching. Interfaces are not seeded (policy choice).
    private static readonly Type[]?[] AncestorTable = new Type[]?[AnyId + 1];


    /// <summary>
    /// The registered type's base classes, nearest first. (empty for structs)
    /// </summary>
    internal static ReadOnlySpan<Type> AncestorsById(TypeID typeId) => AncestorTable[typeId] ?? [];


    internal static bool IsInFamily(TypeID baseId, TypeID candidateId)
    {
        if (baseId == candidateId) return true;

        var baseType = Resolve(baseId);
        foreach (var ancestor in AncestorsById(candidateId))
            if (ancestor == baseType) return true;

        return false;
    }


    protected internal static TypeID Identify(Type type)
    {
        if (Ids.TryGetValue(type, out var id)) return id;

        // Never hold RegistryLock while waiting for a generic initializer that takes it.
        RuntimeHelpers.RunClassConstructor(typeof(LanguageType<>).MakeGenericType(type).TypeHandle);
        return Ids[type];
    }


    static LanguageType()
    {
        lock (RegistryLock)
        {
            // Block off the first (0th) ID and treat as a None type.
            Types[0] = typeof(None);
            Ids[typeof(None)] = 0;

            // Reserve the 1st ID for the entity column type present in every Archetype.
            // LanguageType<EntityIndex> adopts this reservation when constructed.
            Types[EntityId] = typeof(EntityIndex);
            Ids[typeof(EntityIndex)] = EntityId;
            Counter = EntityId;

            // Register the last (0xFFF) ID as Any type, reserved for future Wildcards.
            Types[AnyId] = typeof(Any);
            Ids[typeof(Any)] = AnyId;
        }
    }


    private struct Any;

    private struct None;


    // Walks the base-class chain without registering ancestors as Components.
    protected static void StoreAncestors(TypeID id, Type type)
    {
        List<Type>? ancestors = null;

        for (var baseType = type.BaseType;
             baseType is not null
             && baseType != typeof(object) && baseType != typeof(ValueType) && baseType != typeof(Enum);
             baseType = baseType.BaseType)
        {
            (ancestors ??= []).Add(baseType);
        }

        if (ancestors is not null) AncestorTable[id] = ancestors.ToArray();
    }
}

internal class LanguageType<T> : LanguageType
{
    // ReSharper disable once StaticMemberInGenericType (we indeed want this unique for each T)
    public static readonly TypeID Id;

    static LanguageType()
    {
        lock (RegistryLock)
        {
            if (Ids.TryGetValue(typeof(T), out var reserved))
            {
                // Adopt a reserved registration (e.g. the entity column type).
                Id = reserved;
                return;
            }

            if (Counter >= MaxTypeId)
            {
                throw new InvalidOperationException($"TypeID space exhausted: no more than {MaxTypeId - 1} distinct Component types can be registered per process.");
            }

            Id = ++Counter;
            Types[Id] = typeof(T);
            StoreAncestors(Id, typeof(T));

            // Runtime lookups may build an archetype immediately after seeing the ID.
            Ids[typeof(T)] = Id;
        }
    }
}
