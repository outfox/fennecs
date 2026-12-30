---
title: 🌈 Streams
outline: [1, 3]
order: 13
description: 'Stream Views are lightweight typed views over fennecs Queries, exposing the For, Job, and Raw runners for fast component iteration and processing.'
---

# Stream Views
... where the real work gets done!

::: info The magic goggles that turn your Queries into super awesome rainbow roads!
![a fennec painting wall in rainbow with a single smooth brush stroke](/img/fennec-stream.png)

:::

::: info THE CLASSIC
# [`For`](Stream.For.md) / [`For<U>`](Stream.For.md) 
One work item at a time. Call a [`ComponentAction`](Delegates.md#ComponentAction-and-UniformComponentAction) or delegate for each Entity in a Query, providing the Components that match the ==Stream Types== as `ref` to the code.  
:neofox_waffle::neofox_waffle::neofox_waffle::neofox_waffle::neofox_waffle::neofox_waffle::neofox_waffle::neofox_nom_waffle:
:::

::: info THE WORKHORSE
# [`Job`](Stream.Job.md) / [`Job<U>`](Stream.Job.md) 
One work item at a time, multi-threaded. Takes a [`ComponentAction`](Delegates.md#ComponentAction-and-UniformComponentAction) delegate and instantly schedules and executes the workload split into chunks, calling it many times in parallel across CPU cores.  
:neofox_waffle::neofox_nom_waffle::neofox_waffle::neofox_nom_waffle::neofox_waffle::neofox_nom_waffle::neofox_waffle::neofox_nom_waffle:
:::

::: danger THE FREIGHT TRAIN
#  [`Raw`](Stream.Raw.md) / [`Raw<U>`](Stream.Raw.md) 
All work items at once, as contiguous memory. Using a [`MemoryAction`](Delegates.md#memoryaction-and-memoryUniformAction), delivers the *entire stream data* of each Archetype directly into your ~~fox~~ delegate in one `Memory<T>` per Stream Type.
:neofox_waffle_long_blurry::neofox_kirby_succ:
:::

## How to obtain a Stream View
You can get a Stream View from a Query, or from a World.
::: code-group
```csharp   [from new Query (shorthand)]
var stream = world.Query<Position, Velocity>().Not<Boring>().Stream();
// This is the tried-and-true way of getting a Stream View from a Query,
// similar to how it was in fennecs 0.4.x but modernized by splitting
// the resolution of the Query from the matching from the Stream's
// iteration and execution. Queries compile fast and are cached!
// Stream<>.Query provides you access to the underlying Query just in case.
```
```csharp   [from existing Query]
var stream = world.Query().Has<Position>().Has<Velocity>().Not<Boring>().Compile();
// Query with arbitrary complexity of Expressions, and any number of Streams
var positions = query.Stream<Position>();
var velocities = query.Stream<Velocity>();
var both = query.Stream<Position, Velocity>();
var swap = query.Stream<Velocity, Position>();
```
```csharp   [from World (super shorthand)]
var query = world.Stream<Position, Velocity>();
// The super-foxy minimal boilerplate shorthand version!
// Disadvantage: Only up to 5 simple Has<T> Query Expressions.
// Internally also compiles a (new) cached Query and returns
// a view to *that*, because even though a World *is* a Query, it 
// can get too large to filter + iterate compared to simple Queries.
```
:::

#### `Stream<C1>`
#### `Stream<C1,C2>`
#### `Stream<C1,C2,C3>`
#### `Stream<C1,C2,C3,C4>`
#### `Stream<C1,C2,C3,C4,C5>`

Entities in Queries (including Worlds) and their Components can be read and modified using the extremely light-weight **Stream Views**. Dubbed `Stream<>` in **fenn**ecs code and loosely related to [zip iterators](https://learn.microsoft.com/en-us/dotnet/api/system.linq.enumerable.zip), their inner workings are tailored specifically to high-performance Entity-Component System use cases.

::: tip :neofox_rainbow: STREAM VIEWS WILL LET YOU ...
1. ... call a set of Runners, passing [`Delegate Actions`](Delegates.md) where you read and write the components in your own custom code. Your action will be run in heavily optimized, super-tight, unrolled loops; most which can even be run in parallel.

1. ... enumerate each Entity in its underlying Query, together with each Component matching the View's Stream Types, as `ValueTuple(Entity, C1, C2, ...)`. This is awesome for Unit tests and easy inspection of your data, and prototyping behaviours using LINQ.
 
3. ... give you safe (and `unsafe`) access to all the Components of all the Entities matched by the Query - as contiguous blocks of `Memory<C>`, for you do anything with that you can imagine. 
:::

## Internals
Each Stream has an underlying Query, and any number of Streams can be created as views into the same Query. When it comes to processing data, Stream Views are <ins>practically always</ins> your first go-to solution in **fenn**ecs. 

You can get so much work done with these bad bois! *(slaps roof)*

## Stream Types
The type parameters `C1` through `C5` are also known as the **Stream Types**. These are the types of Components that a specific Stream's Runners (e.g. `For`, `Job` and `Raw`) can supply to your code.

### Need a sixth component?

If you only care whether a component exists, put it in `Has<T>()`. That leaves all five
stream slots free. If you also need its value occasionally, use `For` with `in EntityRef`.

```cs
var movers = world.Query<Velocity, Position>().Has<SpeedLimit>().Stream();
movers.For((in EntityRef e, in Velocity v, ref Position p) =>
{
    if (v.X > 0) p.X += Math.Min(v.X, e.Ref<SpeedLimit>().Max);
});
```

The same trick works with five stream types. `Has<SpeedLimit>()` guarantees the extra
component exists. Each `Ref<T>()` costs a storage lookup, so keep frequently accessed
components in the stream. Use an exact match and keep the reference inside the callback.
Only `For` provides `EntityRef`.

## Runners - Executing Workloads

Each Stream View offers a set of ==Runners== to execute code in batches or parallelized on all Entities in its Query - `For`, `Job`, and `Raw`, or the `ValueTuples` in the `Stream` itself. Their order is determined from your declaration of the `Stream<>`. 

You then pass a delegate (anonymous lambda/delegate or named method, static or instance) to one of three functions, and your code gets run for each Entity. Easy as that for starters, but with some cool twists later!
