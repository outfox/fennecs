// SPDX-License-Identifier: MIT

using System.Numerics;

namespace fennecs.demos.tinyffr.Cubes;

/// <summary>
///     The calling convention shared by all Cubes modes, mirroring the Godot version of the demo:
///     Activate / Deactivate / SetSimulatedCount / UpdateSim.
/// </summary>
internal interface ICubeSim : IDisposable
{
    /// <summary>The most Entities this mode can reasonably handle.</summary>
    int MaxCount { get; }

    void Activate();

    void Deactivate();

    void SetSimulatedCount(int count);

    void UpdateSim(float time, Vector3 amplitude, float cubeCount, float dt);
}
