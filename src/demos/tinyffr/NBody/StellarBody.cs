// SPDX-License-Identifier: MIT

using System.Numerics;
using Egodystonic.TinyFFR.World;

namespace fennecs.demos.tinyffr.NBody;

/// <summary>
///     What the StellarBody node is in the Godot version of this demo: the visible side of a star,
///     attached to its Entity as a Component. It owns the star's TinyFFR ModelInstance and its trail.
/// </summary>
internal sealed class StellarBody
{
    public const int TrailLength = 40;

    public required ModelInstance Instance;

    // Stars are simulated in the local space of their cell; this places and scales the cell.
    public required Vector2 Origin;
    public required float Scale;

    // Picks the cell's color from the trail palette.
    public required float Hue;

    // A ring buffer of past positions.
    public readonly Vector2[] Trail = new Vector2[TrailLength];
    public int TrailHead;
    public int TrailCount;
    public int TrailTick;

    public Vector2 ToWorld(Vector2 local) => Origin + local * Scale;

    // Where the star is now, which is where its trail starts.
    public Vector2 Current;

    public void Record(Vector2 world)
    {
        Current = world;
        if (TrailTick++ % 2 != 0) return;

        TrailHead = (TrailHead + 1) % TrailLength;
        Trail[TrailHead] = world;
        TrailCount = Math.Min(TrailCount + 1, TrailLength);
    }
}
