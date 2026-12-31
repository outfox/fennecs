// SPDX-License-Identifier: MIT

using fennecs.reflection;

namespace fennecs.tests.Integration;

/// <summary>
/// The World must stay consistent through bulk despawns, failing deferred operations, and spawns under lock.
/// </summary>
public class ConsistencyTests
{
    private record struct Likes(int Value);

    private record struct Tag(int Value);

    private record struct Position(int Value);


    // Every living Entity must sit exactly where its Meta says. Pass the expected survivors where possible:
    // a corrupted World can lose an Entity and still agree with itself on the count.
    private static void AssertConsistent(World world, params Entity[] survivors)
    {
        var seen = new HashSet<Entity>();
        foreach (var entity in world)
        {
            Assert.True(entity.Alive);
            Assert.True(seen.Add(entity), $"{entity} occupies several rows.");
            var meta = world.GetEntityMeta(entity);
            Assert.Equal(entity, meta.Archetype[meta.Row]);
        }
        Assert.Equal(world.Count, seen.Count);
        if (survivors.Length > 0) Assert.Equal(survivors.Order(), seen.Order());

        // Recycled indices must be unique, or two Entities would share a handle.
        var fresh = Enumerable.Range(0, 5_000).Select(_ => world.Spawn()).ToArray();
        Assert.Equal(fresh.Length, fresh.Distinct().Count());
        foreach (var entity in fresh) entity.Despawn();
    }


    #region Bulk Despawn

    [Fact]
    public void Truncate_Keeps_Tables_Intact_When_Doomed_Are_Targets_In_Same_Archetype()
    {
        using var world = new World();
        var entities = new Entity[20];
        for (var i = 0; i < entities.Length; i++) entities[i] = world.Spawn().Add(new Tag(i));

        // The hub is a target of its own table mates. Its removal moves the survivors while the table is truncated.
        var hub = entities[^1];
        foreach (var entity in entities) entity.Add(new Likes(1), hub);

        world.Query<Tag>().Compile().Truncate(10);

        AssertConsistent(world, entities[..10]);
        for (var i = 0; i < 10; i++)
        {
            Assert.Equal(i, entities[i].Ref<Tag>().Value);
            Assert.False(entities[i].Has<Likes>(Match.Any));
        }
    }


    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(9)]
    public void Truncate_Keeps_Survivors_That_Move_Into_The_Truncated_Archetype(int remaining)
    {
        using var world = new World();
        var targets = new Entity[10];
        var admirers = new Entity[10];
        for (var i = 0; i < 10; i++) targets[i] = world.Spawn().Add(new Tag(i));
        for (var i = 0; i < 10; i++) admirers[i] = world.Spawn().Add(new Tag(100 + i)).Add(new Likes(i), targets[i]);

        world.Query<Tag>().Not<Likes>(Match.Any).Compile().Truncate(remaining);

        AssertConsistent(world, [.. targets[..remaining], .. admirers]);
        for (var i = 0; i < 10; i++)
        {
            Assert.Equal(100 + i, admirers[i].Ref<Tag>().Value);
            Assert.Equal(i < remaining, admirers[i].Has<Likes>(Match.Any));
        }
    }


    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Bulk_Despawn_Spares_Entities_That_Match_Only_After_Losing_A_Relation(bool filtered)
    {
        using var world = new World();
        var target = world.Spawn().Add(new Tag(1));
        var admirer = world.Spawn().Add(new Tag(2)).Add(new Likes(1), target);

        // Not<Likes> excludes the admirer. Losing the relation moves it into a matched Archetype.
        if (filtered) world.Query<Tag>().Stream().Not(Comp<Likes>.Matching(Match.Any)).Despawn();
        else world.Query<Tag>().Not<Likes>(Match.Any).Compile().Despawn();

        Assert.False(target.Alive);
        Assert.False(admirer.Has<Likes>(Match.Any));
        Assert.Equal(2, admirer.Ref<Tag>().Value);
        AssertConsistent(world, admirer);
    }


    [Fact]
    public void Bulk_Despawn_Can_Create_Matching_Archetypes_Underway()
    {
        using var world = new World();
        using var targets = world.Template().Add(new Tag(0)).Add("target");
        var target = targets.Spawn();
        using var admirers = world.Template().Add(new Tag(1)).Add(new Likes(1), target);
        admirers.Spawn(3);
        var query = world.Query<Tag>().Compile();

        // Cleanup needs the {Tag} Archetype, which did not exist so far. The Query matches it as well.
        query.Truncate(0);
        Assert.Empty(world);

        target = targets.Spawn();
        var admirer = world.Template().Add(new Tag(2)).Add(new Position(1)).Add(new Likes(1), target).Spawn();
        world.Query<Tag>().Has<string>().Compile().Despawn();
        AssertConsistent(world, admirer);
        Assert.Equal(2, admirer.Ref<Tag>().Value);
    }


    [Fact]
    public void FilteredStream_Despawn_Waits_For_Lock()
    {
        using var world = new World();
        world.Template().Add(new Tag(1)).Spawn(10);
        var survivor = world.Spawn().Add(new Tag(2)).Add(new Position(1));
        var doomed = world.Query<Tag>().Stream().Not(Comp<Position>.Plain);

        using (world.Lock())
        {
            doomed.Despawn();
            Assert.Equal(11, world.Count);
        }

        Assert.Equal(survivor, Assert.Single(world));
    }


    [Fact]
    public void Despawn_Cleans_Up_Others_When_Entity_Relates_To_Itself()
    {
        using var world = new World();
        var bob = world.Spawn();
        var alice = world.Spawn();
        bob.Add(new Likes(1), bob);
        alice.Add(new Likes(2), bob); // same Archetype as bob

        bob.Despawn();

        Assert.False(alice.Has<Likes>(Match.Any));
        AssertConsistent(world, alice);
    }


    [Fact]
    public void Despawn_Cleans_Up_Several_Relations_To_Same_Target()
    {
        using var world = new World();
        var target = world.Spawn();
        var subject = world.Spawn().Add(new Likes(1), target).Add(new Tag(1), target).Add(new Position(3));

        target.Despawn();
        Assert.False(subject.Has<Likes>(Match.Any));
        Assert.False(subject.Has<Tag>(Match.Any));
        Assert.Equal(3, subject.Ref<Position>().Value);
        AssertConsistent(world);
    }


    [Fact]
    public void Despawn_Cleans_Up_Relations_On_Recycled_Index()
    {
        // No spare indices, so the next spawn reuses the despawned one. (and its emptied Archetype)
        using var world = new World(0);
        var alice = world.Spawn();
        for (var i = 0; i < 3; i++)
        {
            var target = world.Spawn();
            alice.Add(new Likes(i), target);
            target.Despawn();
            Assert.False(alice.Has<Likes>(Match.Any));
        }
    }

    #endregion


    #region Deferred Operations

    [Fact]
    public void Failing_Deferred_Operation_Does_Not_Wedge_World()
    {
        using var world = new World();
        var entity = world.Spawn().Add(new Tag(1));
        var other = world.Spawn();

        var worldLock = world.Lock();
        entity.Add(new Tag(2)); // already present
        other.Add(new Tag(3));
        Assert.Throws<InvalidOperationException>(() => worldLock.Dispose());

        Assert.Equal(World.WorldMode.Immediate, world.Mode);
        Assert.Equal(3, other.Ref<Tag>().Value);

        // Nothing left over that would surface at the next unlock.
        world.Lock().Dispose();
        entity.Add(new Position(1));
        Assert.True(entity.Has<Position>());
    }


    [Fact]
    public void Several_Failing_Deferred_Operations_Are_All_Reported()
    {
        using var world = new World();
        var entity = world.Spawn().Add(new Tag(1));

        var worldLock = world.Lock();
        entity.Add(new Tag(2));
        entity.Remove<Position>();
        var exception = Assert.Throws<AggregateException>(() => worldLock.Dispose());
        Assert.Equal(2, exception.InnerExceptions.Count);
    }

    #endregion


    #region Spawning under Lock

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Template_Spawn_In_Runner_Does_Not_Lose_Writes(bool aspects)
    {
        using var world = new World();
        if (aspects) world.AddAspect("space").Owns<Position>();
        world.Template().Add(new Tag(0)).Spawn(32); // exactly fills the initial storage
        using var template = world.Template().Add(new Tag(-1)).Add(new Position(7));
        using var sameTable = world.Template().Add(new Tag(-1));

        var visits = 0;
        world.Query<Tag>().Stream().For((ref tag) =>
        {
            visits++;
            sameTable.Spawn(4);
            template.Spawn(2);
            tag = new(1);
        });

        Assert.Equal(32, visits);
        Assert.Equal(32 * 7, world.Count);
        Assert.Equal(32, world.Query<Tag>().Stream().Where((in t) => t.Value == 1).Count);
        Assert.Equal(64, world.Query<Position>().Stream().Where((in p) => p.Value == 7).Count);
        AssertConsistent(world);
    }


    [Fact]
    public void Template_With_Needs_Keeps_Values_Of_Deferred_Spawn()
    {
        using var world = new World();
        var other = world.Spawn().Add(new Tag(-1)).Add("fennec");
        using var template = world.Template().Add("fennec").Needs<Tag>().Needs<Position>();
        var wave = new Entity[5];
        Tag[] tags = [new(0), new(1), new(2), new(3), new(4)];
        Position[] positions = [new(10), new(11), new(12), new(13), new(14)];

        using (world.Lock())
        {
            template.Spawn(wave, tags, positions);

            // Changes to the inputs must not reach the deferred wave.
            tags[0] = new(99);
            wave[1].Add(1.5f);
            other.Despawn();
            Assert.All(wave, entity => Assert.True(entity.Alive));
            Assert.All(wave, entity => Assert.False(entity.Has<Tag>()));
        }

        for (var i = 0; i < wave.Length; i++)
        {
            Assert.Equal(i, wave[i].Ref<Tag>().Value);
            Assert.Equal(10 + i, wave[i].Ref<Position>().Value);
            Assert.Equal("fennec", wave[i].Ref<string>());
        }
        Assert.Equal(1.5f, wave[1].Ref<float>());
        AssertConsistent(world);
    }


    [Fact]
    public void Disposed_Template_Still_Spawns_What_It_Promised()
    {
        using var world = new World();
        using (world.Lock())
        {
            using var template = world.Template().Add(new Tag(5));
            template.Spawn(3);
            template.Add(new Tag(6));
        }

        Assert.Equal(3, world.Query<Tag>().Stream().Where((in t) => t.Value == 5).Count);
    }


    [Fact]
    public void Job_Workers_Can_Spawn()
    {
        using var world = new World(0);
        world.Template().Add(new Tag(1)).Spawn(20_000);
        var target = world.Spawn();

        var spawned = new System.Collections.Concurrent.ConcurrentBag<Entity>();
        world.Query<Tag>().Stream().Job((ref tag) =>
        {
            var entity = world.Spawn().Add(new Position(tag.Value)).Add(new Likes(tag.Value), target);
            spawned.Add(entity);
            tag = new(2);
        });

        Assert.Equal(20_000, spawned.Distinct().Count());
        Assert.Equal(40_001, world.Count);
        Assert.All(spawned, entity => Assert.Equal(1, entity.Ref<Position>().Value));
        Assert.Equal(20_000, world.Query<Tag>().Stream().Where((in t) => t.Value == 2).Count);
        AssertConsistent(world);

        target.Despawn();
        Assert.Empty(world.Query().Has<Likes>(Match.Any).Compile());
        AssertConsistent(world);
    }


    [Fact]
    public void Entity_Spawned_Under_Lock_Is_Usable()
    {
        using var world = new World(0);
        using (world.Lock())
        {
            var entity = world.Spawn();
            Assert.True(entity.Alive);
            Assert.Empty(entity.Components);
            Assert.False(entity.Has<Tag>());
            Assert.Contains(entity.ToString(), entity.Dump());

            var brief = world.Spawn();
            brief.Add(new Likes(1), entity);
            entity.Despawn();
        }

        AssertConsistent(world);
        Assert.False(Assert.Single(world).Has<Likes>(Match.Any));
    }

    #endregion


    #region Relations to dead Entities

    [Fact]
    public void Dead_Entity_Does_Not_Convert_To_Match()
    {
        using var world = new World();
        var dead = world.Spawn();
        Match alive = dead;
        Assert.Equal(alive, Match.Relation(dead));
        dead.Despawn();

        Assert.Throws<ObjectDisposedException>(() => { Match _ = dead; });
        Assert.Throws<ObjectDisposedException>(() => Match.Relation(dead));
        Assert.Throws<ObjectDisposedException>(() => world.Query<Likes>(dead));
        Assert.Throws<ObjectDisposedException>(() => world.Query<Tag>().Not<Likes>(dead));
        Assert.Throws<ObjectDisposedException>(() => Comp<Likes>.Matching(dead));
        Assert.Equal(Match.Plain, default(Entity));
    }


    [Fact]
    public void Entity_Of_Disposed_World_Does_Not_Convert_To_Match()
    {
        Entity orphan;
        using (var world = new World()) orphan = world.Spawn();
        Assert.Throws<ObjectDisposedException>(() => Match.Relation(orphan));
    }


    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cannot_Relate_To_Dead_Entity(bool reused)
    {
        using var world = new World(0);
        world.Spawn().Add(new Tag(1));
        var subject = world.Spawn();
        var dead = world.Spawn();
        dead.Despawn();
        if (reused) Assert.Equal(dead.Index, world.Spawn().Index);

        Assert.Throws<ObjectDisposedException>(() => subject.Add<Likes>(dead));
        Assert.Throws<ObjectDisposedException>(() => subject.Add(new Likes(1), dead));
        Assert.Throws<ObjectDisposedException>(() => subject.AddVirtual(new Likes(1), dead));
        Assert.Throws<ObjectDisposedException>(() => world.Template().Add(new Likes(1), dead));
        Assert.Throws<ObjectDisposedException>(() => world.Template().Needs<Likes>(dead));
        Assert.Throws<ObjectDisposedException>(() => world.Query<Tag>().Compile().Batch().Add(new Likes(1), dead));
        Assert.Throws<ObjectDisposedException>(() =>
            world.Query<Tag>().Stream().For((in entity, ref _) => entity.Add(new Likes(1), dead)));

        Assert.Empty(world.Query().Has<Likes>(Match.Any).Compile());
    }


    [Fact]
    public void Has_Tells_Dead_Target_From_Its_Successor()
    {
        using var world = new World(0);
        var subject = world.Spawn();
        var dead = world.Spawn();
        dead.Despawn();
        var successor = world.Spawn();
        Assert.Equal(dead.Index, successor.Index);
        subject.Add(new Likes(1), successor);

        Assert.True(subject.Has<Likes>(successor));
        Assert.False(subject.Has<Likes>(dead));
        Assert.Throws<ObjectDisposedException>(() => subject.Remove<Likes>(dead));

        var visits = 0;
        world.Query<Likes>(Match.Any).Stream().For((in entity, ref _) =>
        {
            visits++;
            Assert.True(entity.Has<Likes>(successor));
            Assert.False(entity.Has<Likes>(dead));
        });
        Assert.Equal(1, visits);
    }


    [Fact]
    public void Target_Dying_Before_Relation_Is_Applied_Throws()
    {
        using var world = new World();
        var subject = world.Spawn().Add(new Tag(1));
        var target = world.Spawn();

        // Deferred: the despawn is ahead of the relation in the queue.
        var worldLock = world.Lock();
        target.Despawn();
        subject.Add(new Likes(1), target);
        var wave = new Entity[2];
        world.Template().Add(new Likes(1), target).Spawn(wave.AsSpan());
        Assert.Equal(2, Assert.Throws<AggregateException>(() => worldLock.Dispose()).InnerExceptions.Count);
        Assert.All(wave, entity => Assert.False(entity.Alive));

        // Stored: the target dies between configuring and using a template or batch.
        target = world.Spawn();
        using var template = world.Template().Add(new Likes(1), target);
        using var batch = world.Query<Tag>().Compile().Batch(AddConflict.Preserve).Add(new Likes(1), target);
        target.Despawn();
        Assert.Throws<ObjectDisposedException>(() => template.Spawn());
        Assert.Throws<ObjectDisposedException>(() => batch.Submit());

        Assert.False(subject.Has<Likes>(Match.Any));
        Assert.Equal(subject, Assert.Single(world));
        AssertConsistent(world);
    }


    [Fact]
    public void Component_TargetEntity_Stays_The_Original_Target()
    {
        using var world = new World(0);
        var subject = world.Spawn();
        var target = world.Spawn();
        subject.Add(new Likes(1), target);
        var component = Assert.Single(subject.Components);

        target.Despawn();
        Assert.Equal(target.Index, world.Spawn().Index);

        Assert.Equal(target, component.targetEntity);
        Assert.False(component.targetEntity.Alive);
    }

    #endregion


    #region Batch

    [Fact]
    public void Batch_Can_Be_Disposed_After_Submit()
    {
        using var world = new World();
        var entity = world.Spawn().Add(new Tag(1));
        var query = world.Query<Tag>().Not<Position>().Compile();

        using (var batch = query.Batch())
        {
            batch.Add(new Position(1)).Submit();
            Assert.Throws<ObjectDisposedException>(() => batch.Submit());
            Assert.Throws<ObjectDisposedException>(() => batch.Add(1));
            Assert.Throws<ObjectDisposedException>(() => batch.Remove<Tag>());
        }
        Assert.True(entity.Has<Position>());

        // Pooled resources that were returned twice would now be shared between these two.
        using var first = query.Batch(AddConflict.Preserve);
        using var second = query.Batch(AddConflict.Preserve);
        Assert.NotSame(first.Additions, second.Additions);
        Assert.NotSame(first.Archetypes, second.Archetypes);
    }


    [Fact]
    public void Deferred_Batch_Survives_Its_Using_Scope()
    {
        using var world = new World();
        var entity = world.Spawn().Add(new Tag(1));
        using (world.Lock())
        {
            using var batch = world.Query<Tag>().Not<Position>().Compile().Batch();
            batch.Add(new Position(1)).Submit();
        }
        Assert.True(entity.Has<Position>());
    }

    #endregion


    #region Links

    private record class Faction(string Name);

    [Fact]
    public void Links_To_Different_Objects_Never_Collide()
    {
        var keys = new HashSet<Key>();
        var objects = Enumerable.Range(0, 200_000).Select(_ => new object()).ToArray();
        Assert.All(objects, item => Assert.True(keys.Add(Key.Of(item))));
        Assert.Equal(Key.Of(objects[0]), Key.Of(objects[0]));
    }


    [Fact]
    public void Links_Are_By_Identity_And_Strings_By_Text()
    {
        using var world = new World();
        var red = new Faction("red");
        var twin = new Faction("red");
        var entity = world.Spawn().Add(Link.With(red)).Add(Link.With(twin));
        Assert.Equal(2, entity.Get<Faction>(Link.Any).Length);
        entity.Remove(red);
        Assert.False(entity.Has(red));
        Assert.True(entity.Has(twin));

        entity.Add(Link.With("den " + 1));
        Assert.True(entity.Has("den " + int.Parse("1")));
    }

    #endregion


    #region Blit

    [Fact]
    public void Blit_Writes_To_What_The_Stream_Iterates()
    {
        using var world = new World();
        var a = world.Spawn();
        var b = world.Spawn();
        var subject = world.Spawn().Add(new Likes(0)).Add(new Likes(1), a).Add(new Likes(2), b);

        world.Query<Likes>(a).Stream().Blit(new Likes(10));
        Assert.Equal([0, 10, 2], Values());

        world.Query<Likes>(Match.Entity).Stream().Blit(new Likes(20));
        Assert.Equal([0, 20, 20], Values());

        world.Query<Likes>(Match.Entity).Stream().Blit(new Likes(30), Match.Plain);
        Assert.Equal([30, 20, 20], Values());

        world.Query<Likes>().Stream().Blit(new Likes(40), b);
        Assert.Equal([30, 20, 40], Values());
        return;

        int[] Values() => [subject.Ref<Likes>().Value, subject.Ref<Likes>(a).Value, subject.Ref<Likes>(b).Value];
    }


    [Fact]
    public void Blit_Object_Handles_Wildcards_And_Missing_Components()
    {
        using var world = new World();
        var target = world.Spawn();
        var both = world.Spawn().Add(new object()).Add(new object(), target);
        var plain = world.Spawn().Add(new object());

        var value = new object();
        world.Query<object>(Match.Any).Stream().Blit(value);
        Assert.Same(value, both.Ref<object>());
        Assert.Same(value, both.Ref<object>(Match.Relation(target)));
        Assert.Same(value, plain.Ref<object>());

        // Not every matched Archetype has this relation.
        var other = new object();
        world.Query<object>().Stream().Blit(other, target);
        Assert.Same(other, both.Ref<object>(Match.Relation(target)));
        Assert.Same(value, plain.Ref<object>());
    }

    #endregion


    #region Templates

    [Fact]
    public void Template_Remove_Of_Missing_Component_Explains_Itself()
    {
        using var world = new World();
        using var template = world.Template().Add(new Tag(1));
        var exception = Assert.Throws<InvalidOperationException>(() => template.Remove<Position>());
        Assert.Contains("no Component matching", exception.Message);

        using var needs = template.Needs<Likes>();
        exception = Assert.Throws<InvalidOperationException>(() => needs.Remove<Position>());
        Assert.Contains("no Component matching", exception.Message);
        needs.Remove<Tag>();
        Assert.False(needs.Spawn(new Likes(1)).Has<Tag>());
    }

    #endregion


    #region Garbage Collection

    [Fact]
    public void GC_Does_What_GCBehaviour_Says()
    {
        Assert.Equal((true, true), Collect(World.GCAction.Nothing));
        Assert.Equal((true, false), Collect(World.GCAction.DisposeEmptyRelationArchetypes));
        Assert.Equal((false, false), Collect(World.GCAction.DisposeEmptyArchetypes));
        Assert.Equal((false, false), Collect(World.GCAction.DefaultBeta));
        return;

        static (bool plain, bool relation) Collect(World.GCAction behaviour)
        {
            using var world = new World { GCBehaviour = behaviour };
            var target = world.Spawn();
            world.Spawn().Add(new Tag(1)).Despawn();
            world.Spawn().Add(new Likes(1), target).Despawn();

            world.GC();
            return (world.Query<Tag>().Compile().Archetypes.Count > 0, world.Query<Likes>(target).Compile().Archetypes.Count > 0);
        }
    }


    [Theory]
    [InlineData(World.GCAction.InvokeOnSingleDespawn)]
    [InlineData(World.GCAction.InvokeOnBulkDespawn)]
    [InlineData(World.GCAction.InvokeOnWorldCatchup)]
    public void GC_Runs_On_Configured_Event_Only(World.GCAction trigger)
    {
        using var world = new World { GCBehaviour = trigger | World.GCAction.DisposeEmptyArchetypes };
        var query = world.Query<Tag>().Compile();

        world.Spawn().Add(new Tag(1)).Despawn();
        Check(World.GCAction.InvokeOnSingleDespawn);

        world.Spawn().Add(new Tag(1));
        query.Despawn();
        Check(World.GCAction.InvokeOnBulkDespawn);

        var entity = world.Spawn().Add(new Tag(1));
        using (world.Lock()) entity.Despawn();
        Check(World.GCAction.InvokeOnWorldCatchup);
        return;

        void Check(World.GCAction occurred)
        {
            Assert.Equal(trigger == occurred ? 0 : 1, query.Archetypes.Count);
            world.GC();
        }
    }


    [Fact]
    public void GC_Compacts_Without_Losing_Data()
    {
        using var world = new World(16) { GCBehaviour = World.GCAction.CompactMeta | World.GCAction.CompactStagnantArchetypes };
        var keep = new Entity[10];
        world.Template().Add(new Tag(1)).Spawn(keep.AsSpan());
        world.Template().Add(new Tag(2)).Spawn(10_000);
        var query = world.Query<Tag>().Compile();
        query.Truncate(10);

        var storage = Assert.Single(query.Archetypes).GetStorage<Tag>(Match.Plain);
        var before = storage.Capacity;
        world.GC();
        Assert.True(storage.Capacity < before);

        Assert.All(keep, entity => Assert.Equal(1, entity.Ref<Tag>().Value));
        world.Template().Add(new Tag(3)).Spawn(20_000);
        for (var i = 0; i < 100; i++) world.Spawn();
        AssertConsistent(world);
    }


    private class Animal;

    private class Fox : Animal;


    [Theory]
    [InlineData(1_000, false)] // room to shrink: the storage moves
    [InlineData(0, true)]      // nothing to shrink: iteration may go on
    public void GC_During_Enumeration_Never_Yields_Stale_Data(int surplus, bool completes)
    {
        using var world = new World();
        var fox = new Fox();
        for (var i = 0; i < 10 + surplus; i++) world.Spawn().Add(fox);
        world.Query<Fox>().Compile().Truncate(10);

        var visits = 0;
        var exception = Record.Exception(() =>
        {
            foreach (var (_, animal) in world.Query<Animal>(Match.Family).Stream())
            {
                Assert.Same(fox, animal);
                visits++;
                world.GC();
            }
        });

        Assert.Equal(completes ? 10 : 1, visits);
        if (completes) Assert.Null(exception);
        else Assert.IsType<InvalidOperationException>(exception);
    }

    #endregion


    #region Jobs on fragmented Queries

    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 1_000)]
    [InlineData(500, 3)]
    public void Filtered_Jobs_Visit_Everything_Exactly_Once(int tables, int perTable)
    {
        using var world = new World();
        for (var i = 0; i < tables; i++)
        {
            var target = world.Spawn();
            using var template = world.Template().Add(new Likes(0), target);
            if (i % 2 == 0) template.Add(new Position(0));
            for (var j = 0; j < perTable; j++) template.Add(new Tag(j)).Spawn();
        }

        var stream = world.Query<Tag>().Stream();
        var filtered = stream.Has(Comp<Position>.Plain).Where((in t) => t.Value % 2 == 0);
        var expected = filtered.Count;

        filtered.Job((ref t) => t = new(t.Value + 10_000));
        Assert.Equal(expected, stream.Where((in t) => t.Value >= 10_000).Count);

        filtered.Job(10_000, (uniform, ref t) => t = new(t.Value + uniform));
        Assert.Equal(expected, stream.Where((in t) => t.Value >= 20_000).Count);

        stream.Blit(new Tag(0));
        filtered.Job((ref t) => t = new(1), (ref t) => t = new(-2));
        Assert.Equal((tables + 1) / 2 * perTable, stream.Where((in t) => t.Value == 1).Count);
        Assert.Equal(tables / 2 * perTable, stream.Where((in t) => t.Value == -2).Count);

        filtered.Job(5, (uniform, ref t) => t = new(uniform), (uniform, ref t) => t = new(-uniform));
        Assert.Equal(tables * perTable, stream.Where((in t) => t.Value is 5 or -5).Count);
    }


    [Fact]
    public void Fragmented_Filtered_Job_Reports_All_Faults_And_Recovers()
    {
        using var world = new World();
        for (var i = 0; i < 200; i++) world.Spawn().Add(new Tag(i)).Add(new Likes(0), world.Spawn());
        var filtered = world.Query<Tag>().Stream().Has(Comp<Likes>.Matching(Match.Any));

        var exception = Assert.Throws<AggregateException>(() => filtered.Job((ref _) => throw new NotSupportedException()));
        Assert.Equal(200, exception.InnerExceptions.Count);
        Assert.All(exception.InnerExceptions, inner => Assert.IsType<NotSupportedException>(inner));

        filtered.Job((ref t) => t = new(-1));
        Assert.Equal(200, world.Query<Tag>().Stream().Where((in t) => t.Value == -1).Count);
    }

    #endregion
}
