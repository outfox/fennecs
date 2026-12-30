// SPDX-License-Identifier: MIT

using System.Numerics;
using Egodystonic.TinyFFR.Assets.Materials;
using Egodystonic.TinyFFR.Assets.Meshes;
using Egodystonic.TinyFFR.World;
using fennecs.demos.godot.Cubes;
using fennecs.demos.tinyffr.Engine;

namespace fennecs.demos.tinyffr.Cubes;

/// <summary>
///     Mode 1) fennecs + ModelInstances. The Entities hold a Position, an index, and the cube's own
///     TinyFFR ModelInstance: a small struct handle, stored by value right next to the Position.
///     A single Stream.For runs the motion math and writes each Entity's world matrix.
/// </summary>
internal sealed class SimFennecsInstances : ICubeSim
{
    private readonly DemoHost _host;
    private readonly Scene _scene;
    private readonly Mesh _mesh;
    private readonly Material _material;

    // Fennecs: The World that will contain the Entities.
    private readonly World _world = new();

    // Fennecs: The Stream used to simulate the Entities.
    private readonly Stream<ModelInstance, Vector3, int> _stream;


    public SimFennecsInstances(DemoHost host, Scene scene, Mesh mesh, Material material)
    {
        _host = host;
        _scene = scene;
        _mesh = mesh;
        _material = material;
        _stream = _world.Query<ModelInstance, Vector3, int>().Stream();
    }


    public int MaxCount => CubeMotion.MaxEntities;


    public void Activate()
    {
    }


    public void Deactivate() => SetSimulatedCount(0);


    public void SetSimulatedCount(int count)
    {
        count = Math.Min(count, MaxCount);
        var difference = count - _stream.Count;

        for (var n = 0; n < difference; n++)
        {
            var instance = _host.Factory.ObjectBuilder.CreateModelInstance(_mesh, _material);
            _scene.Add(instance);
            _world.Spawn().Add(instance).Add<Vector3>().Add<int>();
        }

        if (difference < 0)
        {
            // The engine objects are not garbage collected: release each one along with its Entity.
            // (the Despawn is deferred until the runner is done)
            _stream.For((Scene: _scene, Keep: count), static (uniform, in entity, ref instance, ref _, ref index) =>
            {
                if (index < uniform.Keep) return;
                uniform.Scene.Remove(instance);
                instance.Dispose();
                entity.Despawn();
            });
        }

        // Keep indices contiguous 0..n-1 so the motion pattern is the same in every mode.
        var i = 0;
        _stream.For((ref ModelInstance _, ref Vector3 _, ref int index) => index = i++);
    }


    public void UpdateSim(float time, Vector3 amplitude, float cubeCount, float dt)
    {
        var uniform = (time, amplitude, cubeCount, CubeMotion.CubeScale(cubeCount) * CubesDemo.WorldScale, dt);

        // Engine calls are not thread safe, so this mode has to stay on one core.
        _stream.For(uniform, UpdateCube);
    }


    private static void UpdateCube(
        (float Time, Vector3 Amplitude, float CubeCount, float Size, float Dt) uniform,
        ref ModelInstance instance,
        ref Vector3 position,
        ref int index)
    {
        CubeMotion.Simulate(index, uniform.Time, uniform.CubeCount, uniform.Dt, ref position);

        // Cubes beyond the visible count are collapsed to nothing rather than removed from the scene.
        var matrix = Matrix4x4.CreateScale(index < uniform.CubeCount ? uniform.Size : 0f);
        matrix.Translation = position * uniform.Amplitude;
        instance.SetWorldMatrixWithoutUpdatingTransform(in matrix);
    }


    public void Dispose()
    {
        Deactivate();
        _world.Dispose();
    }
}
