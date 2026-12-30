// SPDX-License-Identifier: MIT

using System.Numerics;
using fennecs.demos.godot.Cubes;
using fennecs.demos.tinyffr.Engine;

namespace fennecs.demos.tinyffr.Cubes;

/// <summary>
///     Modes 2+3) fennecs + vertex buffer. The Entities hold a Vector3 Position and an integer index.
///     Stream.For (mode 2) or Stream.Job (mode 3) runs the motion math; Stream.Raw then expands each
///     Archetype's Position storage straight into the vertex buffer of a <see cref="CubeBatch" />.
/// </summary>
internal sealed class SimFennecsBuffer : ICubeSim
{
    private readonly CubeBatch _batch;

    // Mode 3 runs the simulation as a parallel Job; mode 2 uses a single-threaded For.
    private readonly bool _useJobs;

    // Fennecs: The World that will contain the Entities.
    private readonly World _world = new();

    // Fennecs: The Stream used to simulate the Entities.
    private readonly Stream<Vector3, int> _stream;

    // Fennecs: A view into the same World that only exports the Positions to the renderer.
    private readonly Stream<Vector3> _exportStream;

    // Running cube index while exporting, in case the Positions span several Archetypes.
    private int _exported;


    public SimFennecsBuffer(CubeBatch batch, bool useJobs)
    {
        _batch = batch;
        _useJobs = useJobs;
        _stream = _world.Query<Vector3, int>().Stream();
        _exportStream = _world.Query<Vector3>().Stream();
    }


    public int MaxCount => CubeMotion.MaxEntities;


    public void Activate()
    {
    }


    public void Deactivate()
    {
        _stream.Query.Despawn();
        _batch.SetVisibleCount(0);
    }


    public void SetSimulatedCount(int count)
    {
        var difference = count - _stream.Count;

        if (difference > 0)
        {
            using var template = _world.Template()
                .Add<int>()
                .Add<Vector3>();
            template.Spawn(difference);
        }

        if (difference < 0) _stream.Query.Truncate(count);

        // Keep indices contiguous 0..n-1 so the motion pattern is the same in every mode.
        var i = 0;
        _stream.For((ref Vector3 _, ref int index) => index = i++);
    }


    public void UpdateSim(float time, Vector3 amplitude, float cubeCount, float dt)
    {
        var uniform = (time, cubeCount, dt);

        // ----------------------- HERE'S WHERE THE SIMULATION WORK IS RUN ------------------------
        // The same static method either runs on one core (For) or all of them (Job).
        // ----------------------------------------------------------------------------------------
        if (_useJobs) _stream.Job(uniform, UpdateCube);
        else _stream.For(uniform, UpdateCube);

        // Engine: Communicate the number of visible Entities to the batch's mesh.
        var visibleCount = (int) cubeCount;
        _batch.SetVisibleCount(visibleCount);
        if (visibleCount == 0) return;

        // HERE IS WHERE THE DATA IS SENT TO TINYFFR: Raw hands over each Archetype's Positions as one
        // contiguous memory block, which the batch expands into cube vertices (on all cores, in Job mode).
        // Note the static anonymous method: it has no allocation baggage of a lambda's closure.
        _exported = 0;
        _exportStream.Raw(
            uniform: (Sim: this, Amplitude: amplitude, Size: CubeMotion.CubeScale(cubeCount) * CubesDemo.WorldScale, Visible: visibleCount),
            action: static ((SimFennecsBuffer Sim, Vector3 Amplitude, float Size, int Visible) uniform, Memory<Vector3> positions) =>
            {
                var sim = uniform.Sim;
                var count = Math.Min(positions.Length, uniform.Visible - sim._exported);
                if (count <= 0) return;

                sim._batch.Write(sim._exported, positions[..count], uniform.Amplitude, uniform.Size, sim._useJobs);
                sim._exported += count;
            });
    }


    private static void UpdateCube((float Time, float CubeCount, float Dt) uniform, ref Vector3 position, ref int index)
    {
        CubeMotion.Simulate(index, uniform.Time, uniform.CubeCount, uniform.Dt, ref position);
    }


    public void Dispose()
    {
        Deactivate();
        _world.Dispose();
    }
}
