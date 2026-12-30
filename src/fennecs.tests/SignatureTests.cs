using System.Collections;
using System.Collections.Immutable;

namespace fennecs.tests;

public class SignatureTests
{
    public static IEnumerable<object[]> EqualCases()
    {
        yield return
        [
            ImmutableSortedSet<TypeExpression>.Empty,
            ImmutableSortedSet<TypeExpression>.Empty,
        ];
        yield return
        [
            new[] { TypeExpression.Of<int>(Match.Plain) }.ToImmutableSortedSet(),
            new[] { TypeExpression.Of<int>(Match.Plain) }.ToImmutableSortedSet(),
        ];
        yield return
        [
            new[] { TypeExpression.Of<int>(Match.Plain), TypeExpression.Of<string>(Match.Plain) }.ToImmutableSortedSet(),
            new[] { TypeExpression.Of<int>(Match.Plain), TypeExpression.Of<string>(Match.Plain) }.ToImmutableSortedSet(),
        ];
        yield return
        [
            new[] { TypeExpression.Of<int>(Match.Plain), TypeExpression.Of<string>(Link.With("Hello World")) }.ToImmutableSortedSet(),
            new[] { TypeExpression.Of<string>(Link.With("Hello World")), TypeExpression.Of<int>(Match.Plain) }.ToImmutableSortedSet(),
        ];
        yield return
        [
            new[] { TypeExpression.Of<int>(Match.Plain), TypeExpression.Of<string>(Match.Plain) }.ToImmutableSortedSet(),
            new[] { TypeExpression.Of<string>(Match.Plain), TypeExpression.Of<int>(Match.Plain) }.ToImmutableSortedSet(),
        ];
    }


    public static IEnumerable<object[]> NotEqualCases()
    {
        yield return
        [
            new[] { TypeExpression.Of<int>(Match.Plain) }.ToImmutableSortedSet(),
            new[] { TypeExpression.Of<string>(Match.Plain) }.ToImmutableSortedSet(),
        ];
        yield return
        [
            new[] { TypeExpression.Of<int>(Match.Plain), TypeExpression.Of<string>(Match.Plain) }.ToImmutableSortedSet(),
            new[] { TypeExpression.Of<int>(Match.Plain), TypeExpression.Of<string>(Link.With("Hello World")) }.ToImmutableSortedSet(),
        ];
    }


    public static IEnumerable<object[]> AddCases()
    {
        yield return [TypeExpression.Of<int>(Match.Plain)];
        yield return [TypeExpression.Of<float>(TestEntity.Create(123))];
        yield return [TypeExpression.Of<Thread>(Match.Plain)];
    }


    [Theory]
    [MemberData(nameof(EqualCases))]
    internal void Signature_Hash_Identical(ImmutableSortedSet<TypeExpression> a, ImmutableSortedSet<TypeExpression> b)
    {
        var signatureA = new Signature(a);
        var signatureB = new Signature(b);

        Assert.Equal(signatureA, signatureB);
        Assert.Equal(signatureA.GetHashCode(), signatureB.GetHashCode());
    }


    [Theory]
    [MemberData(nameof(NotEqualCases))]
    internal void Signature_Hash_Different(ImmutableSortedSet<TypeExpression> a, ImmutableSortedSet<TypeExpression> b)
    {
        var signatureA = new Signature(a);
        var signatureB = new Signature(b);

        Assert.NotEqual(signatureA, signatureB);
        Assert.NotEqual(signatureA.GetHashCode(), signatureB.GetHashCode());
    }


    [Theory]
    [MemberData(nameof(AddCases))]
    internal void Signature_Add_Remove_Changes_and_Restores_Equality(TypeExpression type)
    {
        var signature = new Signature(Array.Empty<TypeExpression>());
        var changedSignature = signature.Add(type);

        Assert.NotEqual(signature, changedSignature);
        Assert.True(changedSignature.Matches(type));

        var restoredSignature = changedSignature.Remove(type);
        Assert.Equal(signature, restoredSignature);
    }


    [Fact]
    public void Signature_Determines_Set_Comparisons()
    {
        var signatureA = new Signature(TypeExpression.Of<int>(Match.Plain), TypeExpression.Of<string>(Match.Plain));
        var signatureEqual = new Signature(TypeExpression.Of<int>(Match.Plain), TypeExpression.Of<string>(Match.Plain));
        var signatureSubset = new Signature(TypeExpression.Of<int>(Match.Plain));
        var signatureSuperset = new Signature(TypeExpression.Of<int>(Match.Plain), TypeExpression.Of<string>(Match.Plain), TypeExpression.Of<float>(Match.Plain));


        Assert.True(signatureA.SetEquals(signatureEqual));
        Assert.True(signatureA.IsSubsetOf(signatureSuperset));
        Assert.True(signatureA.IsSupersetOf(signatureSubset));
        Assert.True(signatureA.IsProperSubsetOf(signatureSuperset));
        Assert.True(signatureA.IsProperSupersetOf(signatureSubset));
        Assert.True(signatureA.Overlaps(signatureSuperset));
        Assert.True(signatureA.Overlaps(signatureSubset));
        Assert.True(signatureA.Overlaps(signatureEqual));
    }

    [Fact]
    public void Signature_IsSubsetOf_Enumerable()
    {
        var tInt = TypeExpression.Of<int>(Match.Plain);
        var tString = TypeExpression.Of<string>(Match.Plain);
        var tFloat = TypeExpression.Of<float>(Match.Plain);

        var signature = new Signature(tInt, tString);

        IEnumerable<TypeExpression> superset = new List<TypeExpression> { tInt, tString, tFloat };
        IEnumerable<TypeExpression> equal = new List<TypeExpression> { tInt, tString };
        IEnumerable<TypeExpression> disjoint = new List<TypeExpression> { tFloat };

        Assert.True(signature.IsSubsetOf(superset));
        Assert.True(signature.IsSubsetOf(equal)); // a set is a subset of itself
        Assert.False(signature.IsSubsetOf(disjoint));
    }

    [Fact]
    public void Signature_IsProperSubsetOf_Enumerable()
    {
        var tInt = TypeExpression.Of<int>(Match.Plain);
        var tString = TypeExpression.Of<string>(Match.Plain);
        var tFloat = TypeExpression.Of<float>(Match.Plain);

        var signature = new Signature(tInt, tString);

        IEnumerable<TypeExpression> superset = new List<TypeExpression> { tInt, tString, tFloat };
        IEnumerable<TypeExpression> equal = new List<TypeExpression> { tInt, tString };

        Assert.True(signature.IsProperSubsetOf(superset));
        Assert.False(signature.IsProperSubsetOf(equal)); // proper subset must be strictly smaller
    }

    [Fact]
    public void Signature_IsProperSupersetOf_Enumerable()
    {
        var tInt = TypeExpression.Of<int>(Match.Plain);
        var tString = TypeExpression.Of<string>(Match.Plain);

        var signature = new Signature(tInt, tString);

        IEnumerable<TypeExpression> subset = new List<TypeExpression> { tInt };
        IEnumerable<TypeExpression> equal = new List<TypeExpression> { tInt, tString };

        Assert.True(signature.IsProperSupersetOf(subset));
        Assert.False(signature.IsProperSupersetOf(equal)); // proper superset must be strictly larger
    }

    [Fact]
    public void Signature_SetEquals_Enumerable()
    {
        var tInt = TypeExpression.Of<int>(Match.Plain);
        var tString = TypeExpression.Of<string>(Match.Plain);
        var tFloat = TypeExpression.Of<float>(Match.Plain);

        var signature = new Signature(tInt, tString);

        IEnumerable<TypeExpression> equal = new List<TypeExpression> { tInt, tString };
        IEnumerable<TypeExpression> equalWithDuplicates = new List<TypeExpression> { tString, tInt, tInt };
        IEnumerable<TypeExpression> different = new List<TypeExpression> { tInt, tFloat };

        Assert.True(signature.SetEquals(equal));
        Assert.True(signature.SetEquals(equalWithDuplicates)); // set semantics: order and duplicates are irrelevant
        Assert.False(signature.SetEquals(different));
    }

    [Fact]
    public void Signature_Overlaps_ImmutableSortedSet()
    {
        var tInt = TypeExpression.Of<int>(Match.Plain);
        var tString = TypeExpression.Of<string>(Match.Plain);
        var tFloat = TypeExpression.Of<float>(Match.Plain);

        var signature = new Signature(tInt, tString);

        ImmutableSortedSet<TypeExpression> intersecting = [tString, tFloat];
        ImmutableSortedSet<TypeExpression> disjoint = [tFloat];

        Assert.True(signature.Overlaps(intersecting));
        Assert.False(signature.Overlaps(disjoint));
    }

    [Fact]
    public void Signature_Union_Intersect_SymmetricExcept()
    {
        var signatureA = new Signature(TypeExpression.Of<int>(Match.Plain), TypeExpression.Of<string>(Match.Plain));
        var signatureB = new Signature(TypeExpression.Of<int>(Match.Plain), TypeExpression.Of<float>(Match.Plain));
        var signatureC = new Signature(TypeExpression.Of<string>(Match.Plain), TypeExpression.Of<float>(Match.Plain));
        var signatureD = new Signature(TypeExpression.Of<int>(Match.Plain), TypeExpression.Of<string>(Match.Plain), TypeExpression.Of<float>(Match.Plain));

        var union = signatureA.Union(signatureB);
        var intersect = signatureA.Intersect(signatureC);
        var symmetricExcept = signatureA.SymmetricExcept(signatureD);
        var except = signatureA.Except(signatureB);

        Assert.Equal(signatureD, union);
        Assert.Equal(new Signature(TypeExpression.Of<string>(Match.Plain)), intersect);
        Assert.Equal(new Signature(TypeExpression.Of<float>(Match.Plain)), symmetricExcept);
        Assert.Equal(new Signature(TypeExpression.Of<string>(Match.Plain)), except);
    }


    [Fact]
    public void Signature_Has_Equals()
    {
        var signatureA = new Signature(TypeExpression.Of<int>(Match.Plain), TypeExpression.Of<string>(Match.Plain));
        var signatureEqual = new Signature(TypeExpression.Of<int>(Match.Plain), TypeExpression.Of<string>(Match.Plain));
        var signatureSubset = new Signature(TypeExpression.Of<int>(Match.Plain));
        var signatureSuperset = new Signature(TypeExpression.Of<int>(Match.Plain), TypeExpression.Of<string>(Match.Plain), TypeExpression.Of<float>(Match.Plain));

        Assert.True(signatureA.Equals(signatureEqual));
        Assert.False(signatureA.Equals(signatureSubset));
        Assert.False(signatureA.Equals(signatureSuperset));

        Assert.False(signatureA.Equals(null));
        Assert.False(signatureA.Equals(new object()));
    }

    [Fact]
    public void Signature_Has_Enumerator()
    {
        var signature = new Signature(TypeExpression.Of<int>(Match.Plain), TypeExpression.Of<string>(Match.Plain));
        using var enumerator = signature.GetEnumerator();

        Assert.True(enumerator.MoveNext());
        Assert.Equal(TypeExpression.Of<int>(Match.Plain), enumerator.Current);
        Assert.True(enumerator.MoveNext());
        Assert.Equal(TypeExpression.Of<string>(Match.Plain), enumerator.Current);
        Assert.False(enumerator.MoveNext());
    }


    [Fact]
    public void Signature_Has_Clear()
    {
        var signature = new Signature(TypeExpression.Of<int>(Match.Plain), TypeExpression.Of<string>(Match.Plain));
        var cleared = signature.Clear();
        Assert.Empty(cleared);
    }


    [Fact]
    public void Signature_Has_TryGetValue()
    {
        var signature = new Signature(TypeExpression.Of<int>(Match.Plain), TypeExpression.Of<string>(Match.Plain));
        Assert.True(signature.TryGetValue(TypeExpression.Of<int>(Match.Plain), out var value));
        Assert.Equal(TypeExpression.Of<int>(Match.Plain), value);
        Assert.False(signature.TryGetValue(TypeExpression.Of<float>(Match.Plain), out _));
    }


    [Fact]
    public void Signature_Has_Equality_Operator()
    {
        var signatureA = new Signature(TypeExpression.Of<int>(Match.Plain), TypeExpression.Of<string>(Match.Plain));
        var signatureEqual = new Signature(TypeExpression.Of<int>(Match.Plain), TypeExpression.Of<string>(Match.Plain));
        var signatureSubset = new Signature(TypeExpression.Of<int>(Match.Plain));
        var signatureSuperset = new Signature(TypeExpression.Of<int>(Match.Plain), TypeExpression.Of<string>(Match.Plain), TypeExpression.Of<float>(Match.Plain));

        Assert.True(signatureA == signatureEqual);
        Assert.False(signatureA == signatureSubset);
        Assert.True(signatureA != signatureSubset);
        Assert.False(signatureA == signatureSuperset);
        Assert.True(signatureA != signatureSuperset);
    }


    [Fact]
    public void Signature_Has_Indexer()
    {
        var signature = new Signature(TypeExpression.Of<int>(Match.Plain), TypeExpression.Of<string>(Match.Plain));
        Assert.Equal(TypeExpression.Of<int>(Match.Plain), signature[0]);
        Assert.Equal(TypeExpression.Of<string>(Match.Plain), signature[1]);
    }

    [Fact]
    public void Signature_Has_ToString()
    {
        var tInt = TypeExpression.Of<int>(Match.Plain);
        var tString = TypeExpression.Of<string>(Match.Plain);
        var signature = new Signature(tInt, tString);
        Assert.Contains(tString.ToString(), signature.ToString());
        Assert.Contains(tInt.ToString(), signature.ToString());
    }

    [Fact]
    public void Signature_Has_Blank_Enumerator()
    {
        var signature = new Signature(TypeExpression.Of<int>(Match.Plain), TypeExpression.Of<string>(Match.Plain));

        IEnumerable enumerable = signature;

        foreach (var expr in enumerable)
        {
            if (expr is TypeExpression expression)
            {
                Assert.True(expression.Equals(TypeExpression.Of<int>(Match.Plain)) || expression.Equals(TypeExpression.Of<string>(Match.Plain)));
            }
            else
            {
                Assert.Fail();
            }
        }
    }

    [Fact]
    public void Signature_Always_Greater_Than_Default()
    {
        var signature = new Signature(TypeExpression.Of<int>(Match.Plain), TypeExpression.Of<string>(Match.Plain));
        Assert.True(signature.CompareTo(default) > 0);
    }

    [Fact]
    public void Differing_Signature_Of_Same_Length_Comparable_Complementary()
    {
        var signature1 = new Signature(TypeExpression.Of<int>(Match.Plain), TypeExpression.Of<string>(Match.Plain));
        var signature2 = new Signature(TypeExpression.Of<int>(Match.Plain), TypeExpression.Of<float>(Match.Plain));

        Assert.Equal(-1 * signature1.CompareTo(signature2), signature2.CompareTo(signature1));
    }

    [Fact]
    public void Signature_Set_Operations_Match_Component_Expressions()
    {
        var signature1 = new Signature(TypeExpression.Of<int>(Match.Plain), TypeExpression.Of<string>(Match.Plain));

        // the set operations FilteredStream matching is built on (Has = superset, Not = overlap)
        ImmutableSortedSet<TypeExpression> both = [Comp<int>.Plain.Expression, Comp<string>.Plain.Expression];
        ImmutableSortedSet<TypeExpression> ints = [Comp<int>.Plain.Expression];
        ImmutableSortedSet<TypeExpression> floats = [Comp<float>.Plain.Expression];

        Assert.True(signature1.IsSupersetOf(both));
        Assert.True(signature1.IsSupersetOf(ints));
        Assert.False(signature1.IsSupersetOf(floats));

        Assert.True(signature1.Overlaps(ints));
        Assert.False(signature1.Overlaps(floats));
    }
}
