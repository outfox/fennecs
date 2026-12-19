// SPDX-License-Identifier: MIT

using System.Numerics;

namespace fennecs.demos.tinyffr.Battleships;

/// <summary>
///     A ship. In the Godot version this is a Sprite2D in the scene tree that doubles as a Component;
///     here it is a plain object, and still a Component. Its sprite is drawn by the demo's batches.
/// </summary>
internal sealed class Ship
{
    // How long a wreck takes to slip under.
    public const float SinkDuration = 2.2f;

    internal float Speed = 150f;

    internal int Points = 4;

    public int MaxHealth = 8;

    public float Radius = 55f;

    public float TurnRate = 0.8f;

    public readonly Admiralty Faction;

    public int Health;

    public bool Sinking { get; private set; }

    public Vector2 CurrentVelocity;

    public Vector2 GlobalPosition;

    public float Rotation;

    // Wrecks count up to SinkDuration, fading and shrinking as they go.
    public float SinkTime;

    // Per-ship "personality", rolled on spawn. Every captain keeps their own
    // slowly drifting station around the fleet objective and their own idea
    // of a straight line — this is what turns a convoy into a melee.
    internal float OrbitAngle;
    internal float OrbitSpeed;
    internal float OrbitRadius;
    internal float WanderPhase;
    internal float WanderFrequency;
    internal float SmokeTimer;

    // Fire control: the ship designates one target per frame and every
    // turret trains on it — set by BattleShipsDemo.AcquireTargets.
    internal int TargetIndex = -1;

    private readonly Entity _entity;
    private readonly List<Entity> _gunEntities = [];
    private readonly BattleShipsDemo _demo;

    public Ship(BattleShipsDemo demo, Admiralty faction, Vector2 position)
    {
        _demo = demo;
        Faction = faction;
        GlobalPosition = position;
        Health = MaxHealth;

        var rand = Random.Shared;
        OrbitAngle = rand.NextSingle() * MathF.Tau;
        OrbitSpeed = (0.05f + 0.1f * rand.NextSingle()) * (rand.Next(2) == 0 ? -1f : 1f);
        OrbitRadius = 150f + 500f * rand.NextSingle();
        WanderPhase = rand.NextSingle() * MathF.Tau;
        WanderFrequency = 0.2f + 0.5f * rand.NextSingle();

        _entity = demo.World.Spawn();

        // Used for grouping and targeting
        _entity.Add(Link.With(Faction));

        // This is a ship ...
        _entity.Add(this);

        // ... and its state Components
        var goal = Faction.FleetObjective?.Position ?? GlobalPosition + Vector2.UnitX;
        goal += new Vector2(rand.Next(-500, 500), rand.Next(-500, 500));
        var course = MathF.Atan2(goal.Y - GlobalPosition.Y, goal.X - GlobalPosition.X);
        Rotation = course;
        CurrentVelocity = new Vector2(MathF.Cos(course), MathF.Sin(course)) * Speed;
        _entity.Add(new MotionState { Course = course, Position = GlobalPosition, Speed = Speed });

        // Register the Guns as Entities, too
        foreach (var gun in Gun.BattleshipBattery())
        {
            gun.OwnerShip = this;

            var gunEntity = demo.World.Spawn();
            gunEntity.Add(gun);
            _gunEntities.Add(gunEntity);
        }
    }

    /// <summary>A point given relative to the ship (x forward, y to starboard), on the map.</summary>
    public Vector2 ToGlobal(Vector2 local) => GlobalPosition + MathEx.Rotate(local, Rotation);

    public void TakeDamage(int damage)
    {
        if (Sinking) return;
        Health -= damage;
        if (Health > 0) return;
        Sink();
    }

    // Ships don't just vanish — they blow apart, burn, and slip under.
    private void Sink()
    {
        Sinking = true;
        Faction.NotifyShipLost(this);

        foreach (var gunEntity in _gunEntities) gunEntity.Despawn();

        // The ship becomes a Wreck: it keeps its Entity, Ship, and MotionState, but the tag re-sorts it
        // out of the combat queries and into the wreck-drift system, which lets it coast to a stop as
        // it goes down, and despawns it once it is gone.
        _entity.Add<Wreck>();

        _demo.OnShipSunk(this);
    }
}


public struct MotionState
{
    public Vector2 Position;
    public float Course;
    public float Speed;
}


/// <summary>Tag: this ship is going down. Presence is the data.</summary>
public struct Wreck;


internal static class MathEx
{
    public static Vector2 Rotate(Vector2 v, float angle)
    {
        var (sin, cos) = MathF.SinCos(angle);
        return new Vector2(v.X * cos - v.Y * sin, v.X * sin + v.Y * cos);
    }

    public static float Wrap(float value, float min, float max)
    {
        var range = max - min;
        return value - range * MathF.Floor((value - min) / range);
    }

    public static float MoveToward(float from, float to, float delta) =>
        MathF.Abs(to - from) <= delta ? to : from + MathF.Sign(to - from) * delta;
}
