using static fennecs.tests.FamilyComponents;

namespace fennecs.tests;

internal static class FamilyComponents
{
    internal class Animal;
    internal class Fox : Animal;
    internal class Fennec : Fox;
    internal class Rock;
}


public class FamilyMatchTests
{
    private struct Pebble;


    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Colliding_Family_And_Relation_Queries_Cache_And_Dispose_Independently(bool familyFirst)
    {
        using var world = new World();
        // The entity index cancels the differing key kind and world tag in the packed hash.
        var index = (Match.Family.GetHashCode() ^ Match.Entity.GetHashCode()) | world.Tag;
        Assert.InRange(index, 1, ushort.MaxValue);
        Entity target = default;
        for (var i = 0; i < index; i++) target = world.Spawn();
        var relation = Match.Relation(target);
        var plain = world.Spawn().Add(new Fox());
        var related = world.Spawn().Add(new Animal(), target);

        using var first = world.Query<Animal>(familyFirst ? Match.Family : relation);
        using var second = world.Query<Animal>(familyFirst ? relation : Match.Family);
        var a = first.Compile();
        var b = second.Compile();
        Assert.Equal(a.Mask.GetHashCode(), b.Mask.GetHashCode());
        Assert.NotSame(a, b);
        Assert.Equal(plain, Assert.Single(familyFirst ? a : b));
        Assert.Equal(related, Assert.Single(familyFirst ? b : a));

        Assert.Same(a, first.Compile());
        a.Dispose();
        Assert.Same(b, second.Compile());
        Assert.NotSame(a, first.Compile());
    }


    private sealed class NewFox<T> : Fox;


    [Fact]
    public void Concurrent_First_Use_Publishes_Complete_Family_Metadata()
    {
        static void Check<T>(bool typed)
        {
            using var world = new World(1);
            var entity = world.Spawn();
            if (typed) entity.Add(new NewFox<T>());
            else entity.Set(new NewFox<T>());

            using var builder = world.Query<Animal>(Match.Family);
            Assert.Equal(entity, Assert.Single(builder.Compile()));
            Assert.True(entity.Has<Fox>(Match.Family));
            Assert.Equal(LanguageType<NewFox<T>>.Id, LanguageType.Identify(typeof(NewFox<T>)));
        }

        Parallel.For(0, 8, i =>
        {
            Check<int>(i % 2 == 0);
            Check<float>(i % 2 != 0);
            Check<string>(i % 2 == 0);
            Check<bool>(i % 2 != 0);
        });
    }


    [Fact]
    public void Family_Matches_Self_And_Derived_Plain_Components()
    {
        using var world = new World();
        var animal = world.Spawn().Add(new Animal());
        var fox = world.Spawn().Add(new Fox());
        var fennec = world.Spawn().Add(new Fennec());
        var rock = world.Spawn().Add(new Rock());

        var query = world.Query().Has<Animal>(Match.Family).Compile();

        Assert.True(query.Contains(animal));
        Assert.True(query.Contains(fox));
        Assert.True(query.Contains(fennec));
        Assert.False(query.Contains(rock));
        Assert.Equal(3, query.Count);
    }


    [Fact]
    public void Family_Matches_Grandchild_Through_Intermediate_Base()
    {
        using var world = new World();
        var fennec = world.Spawn().Add(new Fennec());

        var foxes = world.Query().Has<Fox>(Match.Family).Compile();
        var animals = world.Query().Has<Animal>(Match.Family).Compile();

        Assert.True(foxes.Contains(fennec));
        Assert.True(animals.Contains(fennec));
    }


    [Fact]
    public void Family_Not_Clause_Excludes_Derived()
    {
        using var world = new World();
        world.Spawn().Add(new Fennec()).Add(42);
        var rocky = world.Spawn().Add(new Rock()).Add(43);

        var query = world.Query().Has<int>().Not<Animal>(Match.Family).Compile();

        Assert.Single(query);
        Assert.True(query.Contains(rocky));
    }


    [Fact]
    public void Family_Any_Clause_Participates()
    {
        using var world = new World();
        var fox = world.Spawn().Add(new Fox()).Add(1);
        var rock = world.Spawn().Add(new Rock()).Add(2);
        world.Spawn().Add(3);

        var query = world.Query().Has<int>()
            .Any<Animal>(Match.Family)
            .Any<Rock>()
            .Compile();

        Assert.Equal(2, query.Count);
        Assert.True(query.Contains(fox));
        Assert.True(query.Contains(rock));
    }


    [Fact]
    public void Family_On_Struct_Matches_Only_Itself()
    {
        using var world = new World();
        var pebble = world.Spawn().Add(new Pebble());
        world.Spawn().Add(new Rock());

        var query = world.Query().Has<Pebble>(Match.Family).Compile();

        Assert.Single(query);
        Assert.True(query.Contains(pebble));
    }


    [Fact]
    public void Family_Does_Not_Match_Relations_Or_Links()
    {
        using var world = new World();
        var target = world.Spawn();
        world.Spawn().Add(new Fox(), target);       // Entity relation backed by Fox
        world.Spawn().Add(Link.With("linked"));

        var query = world.Query().Has<Animal>(Match.Family).Compile();

        Assert.Empty(query);
    }


    [Fact]
    public void Family_Works_In_FilteredStream()
    {
        using var world = new World();
        world.Spawn().Add(new Fennec()).Add(1);
        world.Spawn().Add(new Rock()).Add(2);
        world.Spawn().Add(3);

        var stream = world.Query<int>().Stream();

        Assert.Equal(1, stream.Has(Comp<Animal>.Matching(Match.Family)).Count);
        Assert.Equal(2, stream.Not(Comp<Animal>.Matching(Match.Family)).Count);
    }


    private class Counter
    {
        public int Value;
    }


    [Fact]
    public void Family_Stream_Readonly_For_Visits_Self_And_Derived()
    {
        using var world = new World();
        world.Spawn().Add(new Animal());
        world.Spawn().Add(new Fox());
        world.Spawn().Add(new Fennec());
        world.Spawn().Add(new Rock());

        var stream = world.Query<Animal>(Match.Family).Stream();

        var visited = 0;
        var fennecs = 0;
        stream.For((in Animal animal) =>
        {
            visited++;
            if (animal is Fennec) fennecs++;
        });

        Assert.Equal(3, visited);
        Assert.Equal(1, fennecs);
    }


    [Fact]
    public void Family_Stream_Readonly_For_Mutates_Through_Base_Reference()
    {
        using var world = new World();
        world.Spawn().Add(new Counter());

        var derived = new DerivedCounter();
        world.Spawn().Add(derived);

        var stream = world.Query<Counter>(Match.Family).Stream();
        stream.For((in Counter counter) => counter.Value++);

        Assert.Equal(1, derived.Value);
    }

    private class DerivedCounter : Counter;


    [Fact]
    public void Family_Stream_Readonly_For_Uniform_And_Entity_Variants()
    {
        using var world = new World();
        world.Spawn().Add(new Fox());
        world.Spawn().Add(new Fennec());

        var stream = world.Query<Fox>(Match.Family).Stream();

        var sum = new Counter();
        stream.For(sum, (Counter uniform, in Fox _) => uniform.Value++);
        Assert.Equal(2, sum.Value);

        var entities = new List<Entity>();
        stream.For((in EntityRef entity, in Fox _) => entities.Add(entity));
        Assert.Equal(2, entities.Count);
        Assert.Equal(2, entities.Distinct().Count());
    }


    [Fact]
    public void Family_Stream_Enumeration_Yields_Derived_As_Base()
    {
        using var world = new World();
        world.Spawn().Add(new Fox());
        world.Spawn().Add(new Fennec());

        var stream = world.Query<Animal>(Match.Family).Stream();

        var animals = stream.Select(tuple => tuple.Item2).ToList();
        Assert.Equal(2, animals.Count);
        Assert.Contains(animals, animal => animal is Fennec);
        Assert.Contains(animals, animal => animal is Fox and not Fennec);
    }


    [Fact]
    public void Family_Struct_Stream_Behaves_As_Plain()
    {
        using var world = new World();
        world.Spawn().Add(new Pebble());

        var stream = world.Query<Pebble>(Match.Family).Stream();

        var visited = 0;
        stream.For((in Pebble _) => visited++);
        Assert.Equal(1, visited);
    }


    [Fact]
    public void Family_Stream_Guards_Writable_Surfaces()
    {
        using var world = new World();
        world.Spawn().Add(new Animal());

        var stream = world.Query<Animal>(Match.Family).Stream();

        Assert.Throws<InvalidOperationException>(() => stream.For((ref Animal _) => { }));
        Assert.Throws<InvalidOperationException>(() => stream.For(0, (int _, ref Animal _) => { }));
        Assert.Throws<InvalidOperationException>(() => stream.Raw(_ => { }));
        Assert.Throws<InvalidOperationException>(() => stream.Blit(new Animal()));
        Assert.Throws<InvalidOperationException>(() => stream.Has(Comp<Rock>.Plain));
        Assert.Throws<InvalidOperationException>(() => stream.Not(Comp<Rock>.Plain));
        Assert.Throws<InvalidOperationException>(() => stream.Job((ref Animal _) => { }));
        Assert.Throws<InvalidOperationException>(() => stream.Job(0, (int _, ref Animal _) => { }));
    }


    [Fact]
    public void Family_For_Mixes_In_And_Ref_With_Method_Groups_And_Uniforms()
    {
        using var world = new World();
        var stream = world.Stream<Animal, int>(Match.Family, Match.Plain);
        var entity = world.Spawn().Add(new Fox()).Add(new Fennec()).Add(0);

        static void Apply(in Animal animal, ref int value) => value += animal is Fennec ? 10 : 1;
        stream.For(Apply);
        Assert.Equal(11, entity.Ref<int>());

        stream.For(2, (int multiplier, in EntityRef e, in Animal _, ref int value) =>
        {
            Assert.Equal(entity, (Entity)e);
            value *= multiplier;
        });
        Assert.Equal(44, entity.Ref<int>());
        Assert.Throws<InvalidOperationException>(() => stream.For((ref Animal _, ref int _) => { }));
        Assert.Throws<InvalidOperationException>(() => world.Stream<Fox>().Blit(new Fox(), Match.Family));
    }


    [Fact]
    public void Family_For_Reads_Derived_Storage_And_Replaces_Exact_Outputs()
    {
        using var world = new World();
        var entity = world.Spawn().Add(new Fennec()).Add(2).Add(1L).Add(false).Add("");
        var stream = world.Stream<Animal, int, long, bool, string>(
            Match.Family, Match.Plain, Match.Plain, Match.Plain, Match.Plain);

        stream.For(4, static (int scale, in EntityRef e, in Animal a, in int i, ref long total,
            out bool flag, out string name) =>
        {
            total += i * scale;
            flag = total > scale;
            name = a.GetType().Name;
            Assert.Same(e.Ref<Fennec>(), a);
        });

        Assert.Equal(9L, entity.Ref<long>());
        Assert.True(entity.Ref<bool>());
        Assert.Equal(nameof(Fennec), entity.Ref<string>());
        Assert.Throws<InvalidOperationException>(() => world.Stream<int, Animal>(Match.Plain, Match.Family)
            .For((in int _, out Animal a) => a = new Animal()));
        Assert.Throws<InvalidOperationException>(() => world.Stream<Animal>(Match.Family)
            .Job((out Animal a) => a = new Animal()));
    }


    [Fact]
    public void Mixed_For_Also_Handles_Ordinary_Wildcards()
    {
        using var world = new World();
        var target = world.Spawn();
        var entity = world.Spawn().Add(2).Add(3, target).Add(0L);
        world.Stream<int, long>(Match.Any, Match.Plain)
            .For((in int value, ref long total) => total += value);
        Assert.Equal(5L, entity.Ref<long>());
    }


    [Fact]
    public void Family_For_And_Enumeration_Visit_The_Same_Cross_Product()
    {
        using var world = new World();
        var fox = new Fox();
        var fennec = new Fennec();
        world.Spawn().Add(fox).Add(fennec);
        var stream = world.Stream<Animal, Animal>(Match.Family);
        var visits = new List<(Animal, Animal)>();
        stream.For((in Animal a, in Animal b) => visits.Add((a, b)));

        Assert.Equal(1, stream.Count);
        Assert.Equal(4, visits.Distinct().Count());
        Assert.Equal(stream.Select(row => (row.Item2, row.Item3)), visits);
    }


    [Fact]
    public void Family_For_Resolves_Five_Slots_And_Uses_Current_Storage_After_Growth()
    {
        using var world = new World();
        var stream = world.Stream<Animal, float, Fox, int, long>(
            Match.Family, Match.Plain, Match.Family, Match.Plain, Match.Plain);
        var first = world.Spawn().Add(1).Add(new Fennec()).Add(2f).Add(0L);
        static void Update(in Animal animal, in float delta, in Fox fox, ref int count, ref long total)
        {
            Assert.Same(animal, fox);
            total += count++ * (long)delta;
        }
        stream.For(Update);
        for (var i = 0; i < 128; i++) world.Spawn().Add(1).Add(new Fennec()).Add(2f).Add(0L);
        stream.For(Update);
        Assert.Equal(6L, first.Ref<long>());
        Assert.Equal(128, stream.Count(row => row.Item6 == 2L));
        Assert.Throws<InvalidOperationException>(() =>
            stream.For((in Animal _, in float _, ref Fox _, ref int _, ref long _) => { }));
    }


    [Fact]
    public void Family_Read_And_Remove_Cover_Only_Plain_Family_Components()
    {
        using var world = new World();
        var target = world.Spawn();
        var entity = world.Spawn().Add(new Fox()).Add(new Fennec()).Add(new Fox(), target);
        Assert.Equal(2, entity.Get<Animal>(Match.Family).Length);
        entity.Remove<Animal>(Match.Family);
        Assert.False(entity.Has<Animal>(Match.Family));
        Assert.True(entity.Has<Fox>(target));

        entity.Add(new Fennec()).Clear(typeof(Animal), Match.Family);
        Assert.False(entity.Has<Fennec>());
        entity.Add(new Fennec());
        world.Query().Has<Fox>(Match.Family).Compile().Remove<Animal>(Match.Family);
        Assert.False(entity.Has<Fennec>());
        Assert.True(entity.Has<Fox>(target));

        using var template = world.Template().Add(new Fox()).Remove<Animal>(Match.Family);
        Assert.False(template.Spawn().Has<Fox>());
    }


    [Fact]
    public void Strict_Removal_Rejects_Partial_Family_Matches()
    {
        using var world = new World();
        using var family = world.Query().Has<Animal>(Match.Family).Compile().Batch();
        Assert.Throws<InvalidOperationException>(() => family.Remove<Animal>());
        Assert.Throws<InvalidOperationException>(() => family.Remove<Fennec>());
        using var target = world.Query().Has<Animal>(Match.Target).Compile().Batch();
        Assert.Throws<InvalidOperationException>(() => target.Remove<Animal>(Match.Family));
        using var any = world.Query().Any<Fox>().Any<Rock>().Compile().Batch();
        Assert.Throws<InvalidOperationException>(() => any.Remove<Animal>(Match.Family));
    }


    [Fact]
    public void Family_Access_Respects_Base_Type_Ownership()
    {
        using var world = new World();
        var other = world.AddAspect("Other", typeof(Fox));
        var entity = world.Spawn().Add(new Fox());
        Assert.False(entity.Has<Animal>(Match.Family));
        Assert.Empty(entity.Get<Animal>(Match.Family));
        var stream = other.Stream<Fox>();
        stream.For((in EntityRef e, ref Fox _) => Assert.False(e.Has<Animal>(Match.Family)));
        Assert.Throws<InvalidOperationException>(() => stream.Has(Comp<Animal>.Matching(Match.Family)));
        Assert.Throws<InvalidOperationException>(() => stream.Query.Stream<Animal>(Match.Family));
        entity.Clear(typeof(Animal), Match.Family);
        Assert.True(entity.Has<Fox>());

        using var template = world.Template().Add(new Fox()).Add(new Animal()).Needs<int>();
        var spawned = template.Remove<Animal>(Match.Family).Spawn(1);
        Assert.True(spawned.Has<Fox>());
        Assert.False(spawned.Has<Animal>());
    }


    [Fact]
    public void Family_For_Mixes_Inferred_Parameters_And_Defers_Structural_Changes()
    {
        using var world = new World();
        var entity = world.Spawn().Add(new Fennec()).Add(0);
        world.Stream<Animal, int>(Match.Family, Match.Plain).For((in e, in animal, ref value) =>
        {
            e.Remove<Animal>(Match.Family);
            if (animal is Fennec && e.Has<Animal>(Match.Family)) value++;
        });

        Assert.Equal(1, entity.Ref<int>());
        Assert.False(entity.Has<Fennec>());
    }


    [Fact]
    public void Family_Excludes_Runtime_Root_Types()
    {
        using var world = new World();
        world.Spawn().Add(new Fox()).Add(42);
        Assert.Empty(world.Stream<object>(Match.Family));
        Assert.Empty(world.Stream<ValueType>(Match.Family));
    }


    [Fact]
    public void Confirming_A_Derived_Match_Does_Not_Allocate()
    {
        var bits = new ArchetypeBits(new Signature(TypeExpression.Of<Fennec>(Match.Plain)));
        var family = TypeExpression.Of<Animal>(Match.Family);
        Assert.True(bits.MatchesElement(family));
        var before = GC.GetAllocatedBytesForCurrentThread();
        var matches = 0;
        for (var i = 0; i < 100; i++)
            if (bits.MatchesElement(family)) matches++;
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(100, matches);
        Assert.Equal(0, allocated);
    }


    [Fact]
    public void Family_Unrelated_Base_Stays_Unmatched()
    {
        // Exercises both the bloom fast-reject and (on any collision) the precise ancestor confirm.
        var signature = new Signature(
            TypeExpression.Of<Fennec>(Match.Plain),
            TypeExpression.Of<int>(Match.Plain));
        var bits = new ArchetypeBits(signature);

        Assert.True(bits.MatchesElement(TypeExpression.Of<Animal>(Match.Family)));
        Assert.True(bits.MatchesElement(TypeExpression.Of<Fox>(Match.Family)));
        Assert.False(bits.MatchesElement(TypeExpression.Of<Rock>(Match.Family)));
        Assert.False(bits.MatchesElement(TypeExpression.Of<string>(Match.Family)));
    }


    [Fact]
    public void Family_In_Batch_Conflict_Masks()
    {
        // SafeForAddition: an addition is safe when the Not clause filters it out — including via Family.
        var notFamily = new Mask().Not(TypeExpression.Of<Animal>(Match.Family));
        Assert.True(notFamily.SafeForAddition(TypeExpression.Of<Fennec>(Match.Plain)));
        Assert.True(notFamily.SafeForAddition(TypeExpression.Of<Animal>(Match.Plain)));
        Assert.False(notFamily.SafeForAddition(TypeExpression.Of<Rock>(Match.Plain)));

        var plainClause = new Mask().Has(TypeExpression.Of<Fennec>(Match.Plain));
        Assert.True(plainClause.SafeForRemoval(TypeExpression.Of<Animal>(Match.Family)));
        Assert.False(plainClause.SafeForRemoval(TypeExpression.Of<Rock>(Match.Family)));
    }


    [Fact]
    public void Family_Batch_Rejects_Derived_Add_Remove_Conflicts()
    {
        using var world = new World();
        var query = world.Query().Compile();

        using var addFirst = query.Batch(AddConflict.Preserve, RemoveConflict.Allow).Add(new Fennec());
        Assert.Throws<InvalidOperationException>(() => addFirst.Remove<Animal>(Match.Family));

        using var removeFirst = query.Batch(AddConflict.Preserve, RemoveConflict.Allow)
            .Remove<Animal>(Match.Family);
        Assert.Throws<InvalidOperationException>(() => removeFirst.Add(new Fennec()));
        removeFirst.Add(new Rock());
    }


    [Fact]
    public void Family_Query_Does_Not_Guarantee_Exact_Type_Wildcard_Removal()
    {
        using var world = new World();
        var entity = world.Spawn().Add(new Fennec());
        var query = world.Query().Has<Animal>(Match.Family).Compile();

        using (var any = query.Batch(RemoveConflict.Strict))
            Assert.Throws<InvalidOperationException>(() => any.Remove<Animal>(Match.Any));
        using (var target = query.Batch(RemoveConflict.Strict))
            Assert.Throws<InvalidOperationException>(() => target.Remove<Animal>(Match.Target));

        query.Batch(RemoveConflict.Allow).Remove<Animal>(Match.Any).Submit();
        Assert.True(entity.Has<Fennec>());
    }


    [Fact]
    public void Wildcard_Semantics_Unchanged_By_Family_Support()
    {
        using var world = new World();
        var plain = world.Spawn().Add(new Fox());

        // Family never leaks into Any/Target semantics for stored plain components.
        Assert.True(world.Query().Has<Fox>(Match.Any).Compile().Contains(plain));
        Assert.False(world.Query().Has<Fox>(Match.Target).Compile().Contains(plain));
    }
}
