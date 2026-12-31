---
title: Family Matching
order: 2
description: 'Use Match.Family in fennecs 0.8.0 to query a base class and its subclasses, count entities and process each matching component.'
---

# Family matching with `Match.Family`

Use `Match.Family` when you want a query for a base class to include its subclasses.
For example, a character can have both `Burning` and `Regeneration`. A query for
`Effect` can find that character once, or a stream can apply each effect in turn.

## Find each affected character once

Use `Has<Effect>(Match.Family)` when you care whether a character has any effects.
You can keep working with the concrete types elsewhere.

```csharp
using fennecs;

using var world = new World();
var hero = world.Spawn().Add(new Health(10)).Add(new Burning()).Add(new Regeneration());

var affected = world.Query<Health>().Has<Effect>(Match.Family).Stream();
Console.WriteLine(affected.Count); // 1 character

var effects = world.Stream<Effect, Health>(Match.Family, Match.Plain);
effects.For((in Effect effect, ref Health health) => health.Value += effect.Delta);
Console.WriteLine(hero.Ref<Health>().Value); // 8

record struct Health(int Value);
abstract class Effect { public abstract int Delta { get; } }
class Burning : Effect { public override int Delta => -3; }
class Regeneration : Effect { public override int Delta => 1; }
```

You can also use `Match.Family` in `Not` and `Any`. For example,
`world.Query<Health>().Not<Effect>(Match.Family)` selects characters with no effects.

## Visit each effect

Putting `Effect` in the stream gives the callback a value for each matching component.
The hero takes 3 damage and recovers 1 health. Both streams report a `Count` of 1
because they count entities. The second stream calls `For` twice.

You can also enumerate the stream. With multiple wildcard parameters, you get
one visit per combination of matching components.

```csharp
foreach (var (entity, effect, health) in effects)
    Console.WriteLine($"{entity}: {effect.GetType().Name} ({effect.Delta})");
```

Use `in` for the family parameter in [`For`](../Streams/Stream.For.md#choosing-component-access).
You can change members of the object. Assigning a different object could put a
`Regeneration` into storage reserved for `Burning`, so `ref` and `out` throw
before the callback runs. Other parameters can still take `ref` or `out`.

Family streams support `For` and enumeration. They reject `Job`, `Raw`, `Blit`
and filtered views. Put conditions on the query before calling `.Stream()`.
You can still use a family to filter an ordinary stream, for example
`world.Stream<Health>().Has(Comp<Effect>.Matching(Match.Family))`.

## How inheritance affects matching

The type you use when adding a component determines which queries can find it.

| How you add it | `Has<Effect>()` | `Has<Effect>(Match.Family)` | `Has<Burning>()` |
|---|---|---|---|
| `Add(new Burning())` | No | Yes | Yes |
| `Add<Effect>(new Burning())` | Yes | Yes | No |

Matching follows the base classes of plain components in the same
[aspect](/docs/Advanced/Aspects/Queries.md). It skips interfaces and stops before
`object`, `ValueType` and `Enum`. Structs match themselves. Relations and object
links are outside the family.

If you previously added each object under two types, see the
[inheritance cookbook](/cookbook/staples/OOP.md) before switching to family matching.

## Read or remove the whole family

`hero.Get<Effect>(Match.Family)` returns both effects.
`hero.Remove<Effect>(Match.Family)` removes both and leaves `Health` intact.
A [strict batch](CRUD.md) that requires an effect can remove the whole family.
To remove a specific effect in a strict batch, require that concrete type in the query.
