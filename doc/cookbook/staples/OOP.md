---
title: OOP & Inheritance
outline: [2, 3]
order: 4
description: 'Apply different effects in one loop with Match.Family. Learn when to store a component under its concrete type or its base class.'
---

# OOP & Inheritance

Suppose a character can burn and regenerate at the same time. Each effect knows how
to change the character's health. With [family matching](/docs/Basic/Queries/Family.md)
in fennecs 0.8.0, you can add each effect once and call its own implementation of
`Apply` from the same loop.

## Apply effects with a virtual method

```csharp
using fennecs;

using var world = new World();
var hero = world.Spawn().Add(new Health(10)).Add(new Burning()).Add(new Regeneration());

var effects = world.Stream<Effect, Health>(Match.Family, Match.Plain);
effects.For((in Effect effect, ref Health health) => effect.Apply(ref health));

Console.WriteLine(hero.Ref<Health>().Value); // 8
hero.Remove<Burning>();
effects.For((in Effect effect, ref Health health) => effect.Apply(ref health));
Console.WriteLine(hero.Ref<Health>().Value); // 9

record struct Health(int Value);

abstract class Effect
{
    public abstract void Apply(ref Health health);
}

class Burning : Effect
{
    public override void Apply(ref Health health) => health.Value -= 3;
}

class Regeneration : Effect
{
    public override void Apply(ref Health health) => health.Value++;
}
```

The first pass calls both implementations. Once you remove `Burning`, the same
stream picks up just `Regeneration`. You can still use `world.Stream<Burning>()`
for work specific to burning characters, such as drawing flames.

## Migrating from two registrations

Earlier versions of this recipe stored the same object under two types so
both exact queries could find it.

```csharp
var fire = new Burning();
hero.Add<Effect>(fire);
hero.Add<Burning>(fire);
```

A family stream would now apply that fire twice. Keep `hero.Add<Burning>(fire)`
and change the base class stream to `world.Stream<Effect>(Match.Family)`.
For a presence check, use `hero.Has<Effect>(Match.Family)`.

Keep `Add<Effect>(fire)` instead if you want one replaceable effect per character.
In that case, `world.Stream<Effect>()` finds it and `world.Stream<Burning>()` skips it.
The same approach works for an interface when you store the component under that
interface explicitly. Family matching follows class inheritance.
