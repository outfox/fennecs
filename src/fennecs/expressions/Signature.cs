// SPDX-License-Identifier: MIT

using System.Collections;
using System.Collections.Immutable;

namespace fennecs;

/// <summary>
/// <c>ImmutableSortedSet&lt;TypeExpression&gt;</c> whose hash code is a combination of its elements' hashes.
/// TODO: Maybe can be simplified to just use the underlying <c>ImmutableSortedSet</c> directly.
/// </summary>
internal readonly record struct Signature : IEnumerable<TypeExpression>, IComparable<Signature>
{
    private readonly ImmutableSortedSet<TypeExpression> _set = ImmutableSortedSet<TypeExpression>.Empty;

    private readonly int _hashCode;

    /// <inheritdoc />
    public override int GetHashCode() => _hashCode;

    public bool Matches(TypeExpression type) => Contains(type);

    /// <summary>
    /// Creates a new <see cref="Signature"/> from the given values.
    /// </summary>
    /// <param name="values">constituent values of the signature; will be converted to an <see cref="ImmutableSortedSet{T}"/></param>
    public Signature(params TypeExpression[] values) : this(values.ToImmutableSortedSet())
    {
    }


    /// <summary>
    /// Creates a new <see cref="Signature"/> from the given values.
    /// </summary>
    /// <param name="set">a set of constituent values of the signature</param>
    /// <inheritdoc cref="ImmutableSortedSet{T}"/>
    public Signature(ImmutableSortedSet<TypeExpression> set)
    {
        _set = set;
        Count = set.Count;
        _hashCode = BakeHash(_set);
    }


    /// <inheritdoc cref="ImmutableSortedSet{T}.Add"/>
    public Signature Add(TypeExpression value) => new(_set.Add(value));


    /// <inheritdoc cref="ImmutableSortedSet{T}.Contains"/>
    public bool Contains(TypeExpression item) => _set.Contains(item);


    /// <inheritdoc cref="ImmutableSortedSet{T}.Except"/>
    public Signature Except(IEnumerable<TypeExpression> other) => new(_set.Except(other));


    /// <inheritdoc cref="ImmutableSortedSet{T}.Intersect"/>
    public Signature Intersect(IEnumerable<TypeExpression> other) => new(_set.Intersect(other));


    /// <inheritdoc cref="ImmutableSortedSet{T}.Remove"/>
    public Signature Remove(TypeExpression value) => new(_set.Remove(value));


    /// <inheritdoc cref="ImmutableSortedSet{T}.Union"/>
    public Signature Union(IEnumerable<TypeExpression> other) => new(_set.Union(other));

    /// <inheritdoc cref="ImmutableSortedSet{T}.SetEquals"/>
    public bool Equals(Signature other) => _set.SetEquals(other._set);


    /// <inheritdoc />
    // ReSharper disable once NotDisposedResourceIsReturned
    public ImmutableSortedSet<TypeExpression>.Enumerator GetEnumerator() => _set.GetEnumerator();

    IEnumerator<TypeExpression> IEnumerable<TypeExpression>.GetEnumerator() => GetEnumerator();


    /// <inheritdoc />
    public int CompareTo(Signature other)
    {
        if (other._set == default!) return 1;

        // Lexicographic over the sorted elements; enumerators avoid ElementAt's O(log n) per index.
        using var mine = _set.GetEnumerator();
        using var theirs = other._set.GetEnumerator();

        while (true)
        {
            var mineNext = mine.MoveNext();
            var theirsNext = theirs.MoveNext();

            if (!mineNext || !theirsNext) return mineNext.CompareTo(theirsNext);

            var cmp = mine.Current.CompareTo(theirs.Current);
            if (cmp != 0) return cmp;
        }
    }

    /// <inheritdoc />
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();


    private static int BakeHash(IEnumerable<TypeExpression> source)
    {
        var code = new HashCode();
        foreach (var item in source) code.Add(item);
        return code.ToHashCode();
    }

    /// <inheritdoc />
    public override string ToString() => $"~{string.Join(",", _set)}~";

    /// <summary>
    /// Number of constituent values in this signature.
    /// </summary>
    public int Count { get; }

    /// <inheritdoc cref="Enumerable.ElementAt{TSource}(System.Collections.Generic.IEnumerable{TSource},System.Index)"/>
    public TypeExpression this[int index] => _set.ElementAt(index);
}
