// SPDX-License-Identifier: MIT

using System.Numerics;

namespace fennecs.demos.tinyffr.Battleships;

internal enum GunKind
{
    Huge,
    Red,
    DualGray,
}


/// <summary>
///     A turret. Like <see cref="Ship" />, a plain object that is the Component of its own Entity.
/// </summary>
internal sealed class Gun
{
    public GunKind Kind;

    public float Range = 800f;

    public float ReloadTime = 2f;

    /// <summary>Turret traverse speed in radians per second.</summary>
    public float Turning = 2f;

    public int Damage = 1;

    public float BulletSpeed = 600f;

    /// <summary>Aiming error per shot, in degrees — misses are what make a naval battle.</summary>
    public float SpreadDegrees = 2.5f;

    /// <summary>Traverse limits relative to the turret's mounting, in radians.</summary>
    public Vector2 FiringArc = new(-MathF.PI * 2f / 3f, MathF.PI * 2f / 3f);

    public float Cooldown;
    public float Recoil;

    internal Ship OwnerShip = null!; // assigned by the owning Ship

    // Where and how the turret is mounted on its ship.
    internal Vector2 MountPosition;
    internal float MountRotation;

    // Where the sprite sits relative to the turret's pivot; recoil pushes it back.
    internal Vector2 BaseOffset;
    internal Vector2 Offset;

    // The turret's current rotation relative to its ship.
    internal float Rotation;

    internal float BarrelLength;
    internal Vector2[] Muzzles = [];

    public float GlobalRotation => OwnerShip.Rotation + Rotation;

    public Vector2 GlobalPosition => OwnerShip.ToGlobal(MountPosition);

    /// <summary>A point given relative to the turret (x along the barrel), on the map.</summary>
    public Vector2 ToGlobal(Vector2 local) => GlobalPosition + MathEx.Rotate(local, GlobalRotation);


    private static Gun Mount(Gun gun, float x, float y, float rotation, float spriteWidth)
    {
        gun.MountPosition = new Vector2(x, y);
        gun.MountRotation = gun.Rotation = rotation;
        gun.Offset = gun.BaseOffset;
        gun.BarrelLength = spriteWidth * 0.6f;

        // Stagger the opening salvo so broadsides ripple instead of firing as one.
        gun.Cooldown = gun.ReloadTime * Random.Shared.NextSingle();
        return gun;
    }

    private static Gun Heavy(float x, float y, float rotation, Vector2 offset = default, Vector2[]? muzzles = null) => Mount(new Gun
    {
        Kind = GunKind.Huge, Range = 1150f, ReloadTime = 3.5f, Turning = 1.2f, Damage = 2, BulletSpeed = 700f, SpreadDegrees = 2f,
        BaseOffset = offset, Muzzles = muzzles ?? [],
    }, x, y, rotation, 76f);

    private static Gun Light(float x, float y, float rotation) => Mount(new Gun
    {
        Kind = GunKind.Red, Range = 700f, ReloadTime = 1.7f, Turning = 4f, BulletSpeed = 800f, SpreadDegrees = 3.5f,
    }, x, y, rotation, 49f);

    private static Gun Dual(float x, float y) => Mount(new Gun
    {
        Kind = GunKind.DualGray, Range = 850f, ReloadTime = 2.2f, Turning = 3f, BulletSpeed = 750f, SpreadDegrees = 3f,
        BaseOffset = new Vector2(-6f, 0f),
    }, x, y, 0f, 56f);


    /// <summary>
    ///     The armament of the Battleship blueprint: the turrets of Vessels/battleship.tscn in the Godot demo.
    /// </summary>
    public static Gun[] BattleshipBattery() =>
    [
        Heavy(-79f, -0.5f, -MathF.PI, new Vector2(-6f, 0f), [new Vector2(27f, 0f)]),
        Heavy(-48f, 0f, -MathF.PI, new Vector2(-6f, 0f), [new Vector2(27f, 0f)]),
        Light(-73f, -45f, -MathF.PI / 2f),
        Light(-45f, -45f, -MathF.PI / 2f),
        Light(-46f, 41f, MathF.PI / 2f),
        Light(-72f, 42f, MathF.PI / 2f),
        Heavy(22f, -1f, 0f),
        Heavy(60f, 0f, 0f),
        Dual(25f, -34f),
        Dual(25f, 32f),
    ];
}
