// SPDX-License-Identifier: MIT

using fennecs.pools;

namespace fennecs;

internal sealed class Mask : IDisposable
{
    internal readonly SortedSet<TypeExpression> HasTypes = [];
    internal readonly SortedSet<TypeExpression> NotTypes = [];
    internal readonly SortedSet<TypeExpression> AnyTypes = [];

    // Only the query cache compares contents. Pooled masks keep reference identity elsewhere.
    internal static readonly IEqualityComparer<Mask> QueryComparer = EqualityComparer<Mask>.Create(
        static (a, b) => ReferenceEquals(a, b) || a is not null && b is not null
            && a.HasTypes.SetEquals(b.HasTypes) && a.NotTypes.SetEquals(b.NotTypes) && a.AnyTypes.SetEquals(b.AnyTypes),
        static mask => mask.GetHashCode());


    public bool SafeForAddition(TypeExpression addition)
    {
        foreach (var excluded in NotTypes)
            if (excluded.Matches(addition)) return true;
        return false;
    }

    public bool SafeForRemoval(TypeExpression removal)
    {
        foreach (var required in HasTypes)
            if (required.AllowsRemovalOf(removal)) return true;

        // Any guarantees a match only when every alternative is covered.
        foreach (var alternative in AnyTypes)
            if (!alternative.AllowsRemovalOf(removal)) return false;
        return AnyTypes.Count != 0;
    }


    public Mask Has(TypeExpression typeExpression)
    {
        HasTypes.Add(typeExpression);
        return this;
    }


    public Mask Not(TypeExpression typeExpression)
    {
        NotTypes.Add(typeExpression);
        return this;
    }


    public Mask Any(TypeExpression typeExpression)
    {
        AnyTypes.Add(typeExpression);
        return this;
    }


    public void Clear()
    {
        HasTypes.Clear();
        NotTypes.Clear();
        AnyTypes.Clear();
    }


    private int Key()
    {
        var hash = HashCode.Combine(HasTypes.Count);
        hash = HasTypes.Aggregate(hash, HashCode.Combine);
        hash = HashCode.Combine(hash, NotTypes.Count);
        hash = NotTypes.Aggregate(hash, HashCode.Combine);
        hash = HashCode.Combine(hash, AnyTypes.Count);
        hash = AnyTypes.Aggregate(hash, HashCode.Combine);

        return hash;
    }

    /// <inheritdoc />
    public override int GetHashCode() => Key();

    /// <inheritdoc />
    public void Dispose()
    {
        MaskPool.Return(this);
    }


    /// <summary>
    /// Clones the mask and returns a new instance.
    /// </summary>
    /// <remarks>
    /// The new instance should be Disposed after use to re-cycle its resources to the internal pool.
    /// </remarks> 
    public Mask Clone()
    {
        var mask = MaskPool.Rent();
        mask.HasTypes.UnionWith(HasTypes);
        mask.NotTypes.UnionWith(NotTypes);
        mask.AnyTypes.UnionWith(AnyTypes);
        return mask;
    }
}
