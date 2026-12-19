// SPDX-License-Identifier: MIT

using System.Numerics;

namespace fennecs.demos.tinyffr.Battleships;

/// <summary>
/// A shell in flight. Pure component data — no engine object behind it.
/// Thousands of these live only in the World and are drawn in a single
/// batch each frame.
/// </summary>
public struct Projectile
{
    public Vector2 Position;
    public Vector2 Velocity;
    public float Life;
    public float MaxLife;
    public int Damage;
    internal Admiralty Faction;
}


public enum VfxKind
{
    MuzzleFlash,
    Hit,
    Splash,
    Smoke,
    GunSmoke,
    Explosion,
}


/// <summary>
/// One transient battlefield effect: a muzzle flash, shell splash, smoke puff, or explosion. Like
/// <see cref="Projectile"/>, pure component data: each renders as one quad in a shared batch, with
/// its animation frame chosen through its texture coordinates.
/// </summary>
public struct Vfx
{
    public VfxKind Kind;
    public Vector2 Position;
    public Vector2 Velocity;
    public float Rotation;
    public float Spin;
    public float Scale;    // world size in pixels
    public float Growth;   // pixels per second
    public float Age;      // negative = fuse delay before the effect appears
    public float Lifetime;
}
