namespace fennecs.tests.Stream;

public class OrderedRunnerTests
{
    [Fact]
    public void Output_Replaces_Existing_Components_Only()
    {
        using var world = new World();
        var entity = world.Spawn().Add(2).Add(0L);
        var missing = world.Spawn().Add(3);
        var stream = world.Stream<int, long>();

        static void Double(in int value, out long result) => result = value * 2;
        stream.For(Double);
        Assert.Equal(4, entity.Ref<long>());
        stream.Job(3, static (int factor, in int value, out long result) => result = value * factor);
        Assert.Equal(6, entity.Ref<long>());
        Assert.False(missing.Has<long>());

        world.Stream<long>().For(static (out result) => result = 1);
        Assert.Equal(1, entity.Ref<long>());
        world.Stream<long>().Job(static (out result) => result = 0);
        Assert.Equal(0, entity.Ref<long>());
    }


    [Fact]
    public void Ordered_Inputs_And_Updates_Work_For_Jobs_And_Filtered_Views()
    {
        using var world = new World();
        var entity = world.Spawn().Add(2).Add(0L);
        var stream = world.Stream<int, long>();
        stream.Job(static (in x, ref y) => y += x);
        var filtered = stream.Where(static (in long y) => y > 0);
        filtered.For(static (in EntityRef e, in int x, ref long y) => y += x);
        filtered.Job(3, static (int scale, in int x, ref long y) => y += scale * x);
        Assert.Equal(10, entity.Ref<long>());
    }


    [Fact]
    public void Filter_Reads_Old_Output_And_Skipped_Rows_Retain_It()
    {
        using var world = new World();
        var positive = world.Spawn().Add(2).Add(1L);
        var negative = world.Spawn().Add(3).Add(-1L);
        var filtered = world.Stream<int, long>().Where(static (in long old) => old > 0);

        filtered.For(static (in int x, out long y) => y = x);
        Assert.Equal(2, positive.Ref<long>());
        Assert.Equal(-1, negative.Ref<long>());
        filtered.Job(3, static (int factor, in int x, out long y) => y = x * factor);
        Assert.Equal(6, positive.Ref<long>());
        Assert.Equal(-1, negative.Ref<long>());
    }


    [Fact]
    public void Dual_Outputs_Cover_Predicate_And_Archetype_Rejections()
    {
        using var world = new World();
        var pass = world.Spawn().Add(2).Add(0L).Add(true);
        var fail = world.Spawn().Add(-1).Add(0L).Add(true);
        var other = world.Spawn().Add(3).Add(0L);
        var filtered = world.Stream<int, long>().Has(Comp<bool>.Plain).Where(static (in int x) => x > 0);

        filtered.For(5,
            static (int k, in EntityRef e, in int x, out long y) => y = x + k,
            static (int k, in EntityRef e, in int x, out long y) => y = x - k);
        Assert.Equal(7, pass.Ref<long>());
        Assert.Equal(-6, fail.Ref<long>());
        Assert.Equal(-2, other.Ref<long>());

        filtered.Job(
            static (in int x, out long y) => y = x,
            static (in int x, out long y) => y = -x);
        Assert.Equal(2, pass.Ref<long>());
        Assert.Equal(1, fail.Ref<long>());
        Assert.Equal(-3, other.Ref<long>());
    }


    [Fact]
    public void Job_Rejects_Wildcard_Outputs_And_Propagates_Faults()
    {
        using var world = new World();
        world.Spawn().Add(3);
        Assert.Throws<InvalidOperationException>(() => world.Stream<int>(Match.Any).Job((out int x) => x = 1));
        Assert.Throws<AggregateException>(() => world.Stream<int>().Job((out int x) => throw new ArithmeticException()));
    }


    [Fact]
    public void Mixed_Access_Works_With_Jobs_And_Both_Filtered_Runners()
    {
        using var world = new World();
        var positive = world.Spawn().Add(2).Add(1L).Add(false);
        var negative = world.Spawn().Add(-1).Add(1L).Add(false);
        var stream = world.Stream<int, long, bool>();

        static void Apply(in int delta, ref long total, out bool active)
        {
            total += delta;
            active = total > 0;
        }

        stream.Job(Apply);
        Assert.Equal(3L, positive.Ref<long>());
        Assert.True(positive.Ref<bool>());
        Assert.Equal(0L, negative.Ref<long>());
        Assert.False(negative.Ref<bool>());

        var filtered = stream.Where(static (in bool active) => active);
        filtered.For(Apply);
        Assert.Equal(5L, positive.Ref<long>());
        Assert.Equal(0L, negative.Ref<long>());

        filtered.Job(3,
            static (int k, in int x, ref long total, out bool active) => active = (total += k * x) < 0,
            static (int k, in int x, ref long total, out bool active) => active = (total -= k * x) > 0);
        Assert.Equal(11L, positive.Ref<long>());
        Assert.False(positive.Ref<bool>());
        Assert.Equal(3L, negative.Ref<long>());
        Assert.True(negative.Ref<bool>());
    }


    [Fact]
    public void EntityRef_Provides_A_Sixth_Component_Required_By_The_Query()
    {
        using var world = new World();
        var entity = world.Spawn().Add(1).Add(2L).Add(3f).Add(true).Add(0u).Add((byte)7);
        var missing = world.Spawn().Add(1).Add(2L).Add(3f).Add(true).Add(0u);
        var stream = world.Query<int, long, float, bool, uint>().Has<byte>().Stream();

        stream.For(static (in EntityRef e, in int a, in long b, in float c, in bool enabled, out uint total) =>
            total = enabled ? (uint)(a + b + c + e.Ref<byte>()) : 0);

        Assert.Equal(13u, entity.Ref<uint>());
        Assert.Equal(0u, missing.Ref<uint>());
    }
}
