// SPDX-License-Identifier: MIT

using System.Diagnostics;

namespace fennecs;

/// <summary>A specific keyed (relation/link) clause entry with its precomputed bloom pattern.</summary>
internal readonly struct KeyedEntry(TypeExpression expression)
{
    internal readonly TypeExpression Expression = expression;
    internal readonly KeyBloom Pattern = KeyBloom.Of(expression.Raw);
}


internal readonly struct FamilyEntry(TypeID id)
{
    internal readonly TypeID Id = id;
    internal readonly KeyBloom Pattern = PatternFor(LanguageType.Resolve(id));

    internal static KeyBloom PatternFor(Type type) => KeyBloom.Of(unchecked((uint)type.GetHashCode()));
}


/// <summary>
/// One compiled query clause (Has, Not, or Any): its entries bucketed by key form into TypeId
/// requirement planes, plus specific keyed entries with bloom patterns.
/// </summary>
internal readonly struct ClauseBits
{
    /// <summary>TypeIds required as plain Components.</summary>
    internal readonly TypeBits Plain;

    /// <summary>TypeIds required with the Any Wildcard (any key form, including Plain).</summary>
    internal readonly TypeBits WildAny;

    /// <summary>TypeIds required with the Target Wildcard (any non-plain key).</summary>
    internal readonly TypeBits WildTarget;

    /// <summary>TypeIds required with the Entity Wildcard (any specific Entity relation).</summary>
    internal readonly TypeBits WildEntity;

    /// <summary>TypeIds required with the Object Wildcard (any specific Object Link).</summary>
    internal readonly TypeBits WildObject;

    /// <summary>Entries with one specific relation/link target.</summary>
    internal readonly KeyedEntry[] Keyed;

    /// <summary>Union of all <see cref="Keyed"/> patterns: group-level bloom reject in one op.</summary>
    internal readonly KeyBloom KeyedBloom;

    internal readonly FamilyEntry[] Family;

    internal readonly bool IsEmpty;

    internal static readonly ClauseBits Empty = Of([]);


    private ClauseBits(TypeBits plain, TypeBits wildAny, TypeBits wildTarget, TypeBits wildEntity,
        TypeBits wildObject, KeyedEntry[] keyed, KeyBloom keyedBloom, FamilyEntry[] family)
    {
        Plain = plain;
        WildAny = wildAny;
        WildTarget = wildTarget;
        WildEntity = wildEntity;
        WildObject = wildObject;
        Keyed = keyed;
        KeyedBloom = keyedBloom;
        Family = family;
        IsEmpty = plain.IsEmpty && wildAny.IsEmpty && wildTarget.IsEmpty && wildEntity.IsEmpty
                  && wildObject.IsEmpty && keyed.Length == 0 && family.Length == 0;
    }


    internal static ClauseBits Filter(IReadOnlyCollection<Comp> components, Aspect aspect)
    {
        if (components.Count == 0) return Empty;

        var bits = Of(components.Select(comp => comp.Expression));
        foreach (var entry in bits.Family)
            aspect.AssertOwned(new TypeExpression(PrimaryKind.Data, entry.Id, Key.Family));
        return bits;
    }


    internal static ClauseBits Of(IEnumerable<TypeExpression> clause)
    {
        List<TypeID>? plain = null, wildAny = null, wildTarget = null, wildEntity = null, wildObject = null;
        List<FamilyEntry>? family = null;
        List<KeyedEntry>? keyed = null;
        var keyedBloom = KeyBloom.Empty;

        foreach (var expression in clause)
        {
            var key = expression.Key;
            if (key == default)
            {
                (plain ??= []).Add(expression.TypeId);
            }
            else if (key.IsWildcard)
            {
                switch (key.Kind)
                {
                    case SecondaryKind.Any: (wildAny ??= []).Add(expression.TypeId); break;
                    case SecondaryKind.Target: (wildTarget ??= []).Add(expression.TypeId); break;
                    case SecondaryKind.Entity: (wildEntity ??= []).Add(expression.TypeId); break;
                    case SecondaryKind.Object: (wildObject ??= []).Add(expression.TypeId); break;
                    case SecondaryKind.Family: (family ??= []).Add(new FamilyEntry(expression.TypeId)); break;
                    default:
                        throw new NotSupportedException($"Unsupported Wildcard in clause: {expression}");
                }
            }
            else
            {
                Debug.Assert(key.IsRelation, $"Clause entry is neither Plain, Wildcard, nor specific: {expression}");
                var entry = new KeyedEntry(expression);
                (keyed ??= []).Add(entry);
                keyedBloom = keyedBloom.Union(entry.Pattern);
            }
        }

        return new(
            Plane(plain), Plane(wildAny), Plane(wildTarget), Plane(wildEntity), Plane(wildObject),
            keyed?.ToArray() ?? [], keyedBloom, family?.ToArray() ?? []);
    }


    private static TypeBits Plane(List<TypeID>? typeIds)
    {
        if (typeIds is null) return TypeBits.Empty;

        var max = 0;
        foreach (var id in typeIds) max = Math.Max(max, id);

        var words = TypeBits.AllocateFor(max);
        foreach (var id in typeIds) TypeBits.Set(words, id);
        return new(words);
    }
}


/// <summary>A compiled <see cref="Mask"/>: its three clauses in bit-testable form.</summary>
internal readonly struct MaskBits
{
    internal readonly ClauseBits Has;
    internal readonly ClauseBits Not;
    internal readonly ClauseBits Any;

    /// <summary>Hoisted: an empty Any clause always passes.</summary>
    internal readonly bool AnyEmpty;


    private MaskBits(ClauseBits has, ClauseBits not, ClauseBits any)
    {
        Has = has;
        Not = not;
        Any = any;
        AnyEmpty = any.IsEmpty;
    }


    internal static MaskBits Of(Mask mask) =>
        new(ClauseBits.Of(mask.HasTypes), ClauseBits.Of(mask.NotTypes), ClauseBits.Of(mask.AnyTypes));
}


/// <summary>
/// An Archetype's Signature in bit-testable form: per-key-kind TypeId presence planes, plus a bloom
/// filter over its specific keyed (relation/link) expressions.
/// </summary>
/// <remarks>
/// Archetype signatures contain no Wildcards, so the three planes answer every type-level Wildcard
/// question exactly; only specific-key membership needs the bloom (certain NO) and the exact
/// Signature (certain verdict).
/// </remarks>
internal readonly struct ArchetypeBits
{
    /// <summary>TypeIds present as plain Components.</summary>
    internal readonly TypeBits Plain;

    /// <summary>TypeIds present with ≥1 specific Entity-relation key.</summary>
    internal readonly TypeBits Entity;

    /// <summary>TypeIds present with ≥1 specific Object-Link key.</summary>
    internal readonly TypeBits Object;

    /// <summary>Bloom over all specific keyed expressions.</summary>
    internal readonly KeyBloom Keyed;

    /// <summary>
    /// Bloom over the Family expressions of every plain Component's base classes:
    /// a base-type Family query tests one pattern; a miss is certain absence of any derived Component.
    /// </summary>
    internal readonly KeyBloom Family;

    // The exact signature is the precise oracle for specific-key membership after a bloom maybe.
    private readonly Signature _signature;


    internal ArchetypeBits(Signature signature)
    {
        _signature = signature;

        List<TypeID> plain = [], entity = [], obj = [];
        var keyed = KeyBloom.Empty;
        var family = KeyBloom.Empty;

        foreach (var expression in signature)
        {
            Debug.Assert(!expression.isWildcard, $"Archetype Signatures must not contain Wildcards: {expression}");

            var key = expression.Key;
            if (key == default)
            {
                plain.Add(expression.TypeId);

                foreach (var ancestor in LanguageType.AncestorsById(expression.TypeId))
                    family = family.Union(FamilyEntry.PatternFor(ancestor));
            }
            else
            {
                keyed = keyed.Union(KeyBloom.Of(expression.Raw));
                (key.IsObject ? obj : entity).Add(expression.TypeId);
            }
        }

        // All three planes share one allocation width so typical tests stay within one block.
        var max = 0;
        foreach (var expression in signature) max = Math.Max(max, expression.TypeId);

        Plain = Plane(plain, max);
        Entity = Plane(entity, max);
        Object = Plane(obj, max);
        Keyed = keyed;
        Family = family;
    }


    // Precise confirm after a Family bloom maybe: is any plain Component derived from the base type?
    private bool ConfirmFamily(TypeID baseId)
    {
        foreach (var expression in _signature)
        {
            if (expression.Key != default) continue;

            if (LanguageType.IsInFamily(baseId, expression.TypeId)) return true;
        }

        return false;
    }


    // Family test: the base type itself as a plain Component, or bloom + precise derived-type confirm.
    private bool MatchesFamily(in FamilyEntry entry) =>
        Plain.Get(entry.Id) || MatchesDescendant(entry);

    private bool MatchesDescendant(in FamilyEntry entry) =>
        Family.MayContain(entry.Pattern) && ConfirmFamily(entry.Id);


    private static TypeBits Plane(List<TypeID> typeIds, int maxTypeId)
    {
        if (typeIds.Count == 0) return TypeBits.Empty;

        var words = TypeBits.AllocateFor(maxTypeId);
        foreach (var id in typeIds) TypeBits.Set(words, id);
        return new(words);
    }


    /// <summary>Does this Archetype contain a match for the given (possibly Wildcard) expression?</summary>
    internal bool MatchesElement(TypeExpression expression)
    {
        var key = expression.Key;
        var typeId = expression.TypeId;

        if (key == default) return Plain.Get(typeId);

        if (!key.IsWildcard)
            return (key.IsObject ? Object : Entity).Get(typeId)
                   && Keyed.MayContain(KeyBloom.Of(expression.Raw))
                   && _signature.Contains(expression);

        return key.Kind switch
        {
            SecondaryKind.Any => Plain.Get(typeId) || Entity.Get(typeId) || Object.Get(typeId),
            SecondaryKind.Target => Entity.Get(typeId) || Object.Get(typeId),
            SecondaryKind.Entity => Entity.Get(typeId),
            SecondaryKind.Object => Object.Get(typeId),
            SecondaryKind.Family => Plain.Get(typeId) || MatchesDescendant(new FamilyEntry(typeId)),
            _ => throw new NotSupportedException($"Unsupported Wildcard expression: {expression}"),
        };
    }


    /// <summary>Does this Archetype contain a match for every entry of the clause? (Has semantics)</summary>
    internal bool IsSupersetOf(in ClauseBits clause)
    {
        if (!Plain.ContainsAll(clause.Plain)) return false;
        if (!Entity.ContainsAll(clause.WildEntity)) return false;
        if (!Object.ContainsAll(clause.WildObject)) return false;
        if (!TypeBits.ContainsAll2(clause.WildTarget, Entity, Object)) return false;
        if (!TypeBits.ContainsAll3(clause.WildAny, Plain, Entity, Object)) return false;

        foreach (ref readonly var entry in clause.Family.AsSpan())
        {
            if (!MatchesFamily(entry)) return false;
        }

        if (clause.Keyed.Length == 0) return true;
        if (!Keyed.MayContain(clause.KeyedBloom)) return false;

        foreach (var entry in clause.Keyed)
        {
            var gate = entry.Expression.Key.IsObject ? Object : Entity;
            if (!gate.Get(entry.Expression.TypeId)) return false;
            if (!_signature.Contains(entry.Expression)) return false;
        }

        return true;
    }


    /// <summary>Does this Archetype contain a match for at least one entry of the clause? (Not/Any semantics)</summary>
    internal bool Overlaps(in ClauseBits clause)
    {
        if (clause.Plain.Intersects(Plain)) return true;
        if (clause.WildEntity.Intersects(Entity)) return true;
        if (clause.WildObject.Intersects(Object)) return true;
        if (TypeBits.Intersects2(clause.WildTarget, Entity, Object)) return true;
        if (TypeBits.Intersects3(clause.WildAny, Plain, Entity, Object)) return true;

        foreach (ref readonly var entry in clause.Family.AsSpan())
        {
            if (MatchesFamily(entry)) return true;
        }

        // Group-level certain NO in one op; a bloom maybe alone must never count as a hit.
        if (clause.Keyed.Length == 0 || !Keyed.Intersects(clause.KeyedBloom)) return false;

        foreach (var entry in clause.Keyed)
        {
            var gate = entry.Expression.Key.IsObject ? Object : Entity;
            if (gate.Get(entry.Expression.TypeId)
                && Keyed.MayContain(entry.Pattern)
                && _signature.Contains(entry.Expression)) return true;
        }

        return false;
    }


    /// <summary>Does this Archetype match the compiled Mask? (Not overrides Any and Has)</summary>
    internal bool Matches(in MaskBits mask)
    {
        if (Overlaps(mask.Not)) return false;
        if (!IsSupersetOf(mask.Has)) return false;
        return mask.AnyEmpty || Overlaps(mask.Any);
    }
}
