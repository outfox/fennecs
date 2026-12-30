// SPDX-License-Identifier: MIT

namespace fennecs.tests;

public class TypeExpressionTests
{
    private static readonly Entity Target = TestEntity.Create(123);

    [Fact]
    public void ToString_Includes_The_Target_Only_When_Present()
    {
        Assert.Equal("<System.Int32>", TypeExpression.Of<int>(Match.Plain).ToString());
        Assert.EndsWith(" >> wildcard[Family]", TypeExpression.Of<int>(Match.Family).ToString());
        Assert.EndsWith($" >> {Target.Key}", TypeExpression.Of<int>(Target).ToString());
    }


    [Fact]
    public void Is_Distinct()
    {
        var t1 = TypeExpression.Of<int>(Match.Plain);
        var t2 = TypeExpression.Of<ushort>(Match.Plain);
        Assert.NotEqual(t1, t2);
    }


    [Fact]
    public void Is_Sorted_By_TypeId_Ascending()
    {
        var random = new Random(4711);
        for (var i = 1; i < 4_094; i++)
        {
            var index = (uint)random.Next();
            var key = TestEntity.Create(index).Key;
            var t1 = new TypeExpression(PrimaryKind.Data, (TypeID)i, key);
            var t2 = new TypeExpression(PrimaryKind.Data, (TypeID)(i + 1), key);

            Assert.True(t1.CompareTo(t2) < 0);
            Assert.True(t2.CompareTo(t1) > 0);
        }
    }


    [Fact]
    public void Resolves_Component_Type()
    {
        Assert.Equal(typeof(TypeEmpty), TypeExpression.Of<TypeEmpty>(Match.Plain).Type);
    }


    [Fact]
    public void Has_Equality_Operator()
    {
        var t1 = TypeExpression.Of<TypeEmpty>(Match.Plain);
        var t2 = TypeExpression.Of<TypeEmpty>(Match.Plain);
        var t3 = TypeExpression.Of<string>(Match.Plain);
        Assert.True(t1 == t2);
        Assert.False(t1 == t3);
    }


    [Fact]
    public void Has_Inequality_Operator()
    {
        var t1 = TypeExpression.Of<TypeEmpty>(Match.Plain);
        var t2 = TypeExpression.Of<int>(Match.Plain);
        var t3 = TypeExpression.Of<int>(Match.Plain);
        Assert.True(t1 != t2);
        Assert.False(t3 != t2);
    }

    [Fact]
    public void Can_Create_For_Type()
    {
        var tx1 = TypeExpression.Of(typeof(TypeEmpty), Match.Plain);
        var tx2 = TypeExpression.Of(typeof(TypeEmpty), Match.Any);
        var tx3 = TypeExpression.Of(typeof(TypeEmpty), Target);

        Assert.False(tx1.isRelation);
        Assert.True(tx2.isWildcard);
        Assert.True(tx3.isRelation);
    }


    [Fact]
    public void None_Matches_only_None()
    {
        var none = TypeExpression.Of<TypeEmpty>(Match.Plain);
        var any = TypeExpression.Of<TypeEmpty>(Match.Any);
        var obj = TypeExpression.Of<TypeEmpty>(Match.Object);
        var rel = TypeExpression.Of<TypeEmpty>(Match.Entity);

        var ent = TypeExpression.Of<TypeEmpty>(Target);
        var lnk = TypeExpression.Of<TypeEmpty>(Link.With("hello world"));

        Assert.True(none.Matches(none));
        Assert.False(none.Matches(any));
        Assert.False(none.Matches(obj));
        Assert.False(none.Matches(rel));
        Assert.False(none.Matches(ent));
        Assert.False(none.Matches(lnk));
    }


    [Fact]
    public void Any_Matches_only_All()
    {
        var any = TypeExpression.Of<TypeEmpty>(Match.Any);

        var typ = TypeExpression.Of<TypeEmpty>(Match.Plain);
        var ent = TypeExpression.Of<TypeEmpty>(Target);
        var lnk = TypeExpression.Of<TypeEmpty>(Link.With("hello world"));

        Assert.True(any.Matches(typ));
        Assert.True(any.Matches(ent));
        Assert.True(any.Matches(lnk));
    }


    [Fact]
    public void Object_Matches_only_Objects()
    {
        var obj = TypeExpression.Of<TypeEmpty>(Match.Object);

        var typ = TypeExpression.Of<TypeEmpty>(Match.Plain);
        var ent = TypeExpression.Of<TypeEmpty>(Target);
        var lnk = TypeExpression.Of<TypeEmpty>(Link.With("hello world"));

        Assert.False(obj.Matches(typ));
        Assert.False(obj.Matches(ent));
        Assert.True(obj.Matches(lnk));
    }


    [Fact]
    public void Relation_Matches_only_Relations()
    {
        var rel = TypeExpression.Of<TypeEmpty>(Match.Entity);

        var typ = TypeExpression.Of<TypeEmpty>(Match.Plain);
        var ent = TypeExpression.Of<TypeEmpty>(Target);
        var lnk = TypeExpression.Of<TypeEmpty>(Link.With("hello world"));

        Assert.False(rel.Matches(typ));
        Assert.True(rel.Matches(ent));
        Assert.False(rel.Matches(lnk));
    }


    [Fact]
    public void Target_Matches_all_Entity_Target_Relations()
    {
        var rel = TypeExpression.Of<TypeEmpty>(Match.Target);

        var typ = TypeExpression.Of<TypeEmpty>(Match.Plain);
        var ent = TypeExpression.Of<TypeEmpty>(Target);
        var lnk = TypeExpression.Of<TypeEmpty>(Link.With("hello world"));

        Assert.False(rel.Matches(typ));
        Assert.True(rel.Matches(ent));
        Assert.True(rel.Matches(lnk));
    }


    [Fact]
    public void Entity_only_matches_Entity()
    {
        var typ = TypeExpression.Of<TypeEmpty>(Match.Plain);
        var ent = TypeExpression.Of<TypeEmpty>(Target);
        var lnk = TypeExpression.Of<TypeEmpty>(Link.With("hello world"));

        Assert.False(ent.Matches(typ));
        Assert.True(ent.Matches(ent));
        Assert.False(ent.Matches(lnk));
    }

    [Fact]
    public void Kind_is_Data()
    {
        Assert.Equal(PrimaryKind.Data, TypeExpression.Of<TypeEmpty>(Match.Plain).Kind);
        Assert.Equal(PrimaryKind.Data, TypeExpression.Of<TypeEmpty>(Match.Any).Kind);
    }


    [Fact]
    public void Forged_Wildcard_Matches_only_Itself()
    {
        // A Wildcard nibble outside the recognized categories (reserved: Data).
        var forged = new Key((ulong)SecondaryKind.Data << Key.KindShift);
        Assert.True(forged.IsWildcard);

        var expression = new TypeExpression(PrimaryKind.Data, (TypeID)5, forged);
        Assert.True(expression.Matches(expression));
        Assert.False(expression.Matches(new TypeExpression(PrimaryKind.Data, (TypeID)5, Key.Plain)));
    }


    [Fact]
    public void Family_Wildcard_Pairwise_Matches_Plain_Of_Its_Type()
    {
        var family = TypeExpression.Of<string>(Match.Family);
        var plain = TypeExpression.Of<string>(Match.Plain);
        var otherPlain = TypeExpression.Of<int>(Match.Plain);

        Assert.True(family.Matches(plain));
        Assert.False(family.Matches(otherPlain));
        Assert.False(plain.Matches(family));
    }


    private struct TypeEmpty;
}
