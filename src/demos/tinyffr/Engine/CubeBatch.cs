// SPDX-License-Identifier: MIT

using System.Numerics;
using Egodystonic.TinyFFR;
using Egodystonic.TinyFFR.Assets.Materials;
using Egodystonic.TinyFFR.Assets.Meshes;
using Egodystonic.TinyFFR.World;

namespace fennecs.demos.tinyffr.Engine;

/// <summary>
///     Draws up to <c>capacity</c> cubes as ONE mesh in ONE draw call: a TinyFFR DynamicVertexBuffer
///     holding 24 vertices per cube, rewritten on the CPU every frame. TinyFFR has no instanced-mesh
///     API and no custom shaders, so this is its closest equivalent to Godot's MultiMesh.
/// </summary>
public sealed unsafe class CubeBatch : IDisposable
{
    public const int VerticesPerCube = 24;
    public const int TrianglesPerCube = 12;

    private readonly Scene _scene;
    private readonly int _capacity;

    // The engine's own unit cube, taken apart: corner offsets and tangent frames for all 24 vertices.
    private readonly Vector3[] _corners = new Vector3[VerticesPerCube];
    private readonly Quaternion[] _tangents = new Quaternion[VerticesPerCube];

    private DynamicVertexBuffer _buffer;
    private Mesh _mesh;
    private ModelInstance _instance;
    private int _visible;
    private bool _inScene;


    public CubeBatch(DemoHost host, Scene scene, Material material, int capacity)
    {
        _scene = scene;
        _capacity = capacity;

        var meshes = host.Factory.MeshBuilder;

        VertexTriangle[] triangles;
        var readable = meshes.CreateCuboid(
            Cuboid.UnitCube, false, new MeshGenerationConfig(), new MeshCreationConfig { AllowsPerInstanceVertexMutation = true });
        using (var lease = readable.BorrowDefaultVerticesSpan())
        {
            for (var i = 0; i < VerticesPerCube; i++)
            {
                _corners[i] = lease.Span[i].Location.ToVector3();
                _tangents[i] = lease.Span[i].TangentRotation;
            }
        }
        using (var lease = readable.BorrowTrianglesSpan()) triangles = lease.Span.ToArray();
        readable.Dispose();

        _buffer = meshes.CreateDynamicVertexBuffer(capacity * VerticesPerCube, capacity * TrianglesPerCube);
        using (var lease = _buffer.BorrowTrianglesSpan(false, false))
        {
            var span = lease.Span;
            for (var cube = 0; cube < capacity; cube++)
            for (var t = 0; t < TrianglesPerCube; t++)
                span[cube * TrianglesPerCube + t] = triangles[t].ShiftedBy(cube * VerticesPerCube);
        }

        // The cubes never leave this box, so the engine need not re-measure 2.4 million vertices per frame.
        _buffer.SetBoundingBox(new PositionedCuboid(1000f, Location.Origin), true);

        _mesh = _buffer.CreateMesh(..TrianglesPerCube);
        _instance = host.Factory.ObjectBuilder.CreateModelInstance(_mesh, material);
    }


    /// <summary>
    ///     Sets how many cubes are drawn. The mesh is only a view onto a range of the buffer's triangles,
    ///     so this is cheap, but still best done only when the count really changes.
    /// </summary>
    public void SetVisibleCount(int count)
    {
        count = Math.Clamp(count, 0, _capacity);
        if (count == _visible) return;
        _visible = count;

        if (count == 0)
        {
            if (_inScene) _scene.Remove(_instance);
            _inScene = false;
            return;
        }

        var previous = _mesh;
        _mesh = _buffer.CreateMesh(..(count * TrianglesPerCube));
        _instance.SetMesh(_mesh);
        previous.Dispose();

        if (!_inScene) _scene.Add(_instance);
        _inScene = true;
    }


    /// <summary>
    ///     Writes cubes <c>first .. first + centers.Length</c> into the vertex buffer: each center is
    ///     expanded into 24 vertices. The <c>u</c> texture coordinate picks the cube's color from a palette.
    /// </summary>
    public void Write(int first, ReadOnlyMemory<Vector3> centers, Vector3 amplitude, float size, bool parallel)
    {
        var count = Math.Min(centers.Length, _capacity - first);
        if (count <= 0) return;

        var range = (first * VerticesPerCube)..((first + count) * VerticesPerCube);
        using var lease = _buffer.BorrowVerticesSpan(false, false, range);

        fixed (MeshVertex* vertices = lease.Span)
        {
            if (!parallel)
            {
                Expand(vertices, centers.Span[..count], first, amplitude, size);
                return;
            }

            var target = (nint) vertices;
            var chunk = Math.Max(1024, count / (Environment.ProcessorCount * 4));
            var chunks = (count + chunk - 1) / chunk;
            Parallel.For(0, chunks, c =>
            {
                var start = c * chunk;
                var length = Math.Min(chunk, count - start);
                Expand((MeshVertex*) target + start * VerticesPerCube, centers.Span.Slice(start, length), first + start, amplitude, size);
            });
        }
    }


    private void Expand(MeshVertex* vertices, ReadOnlySpan<Vector3> centers, int firstIndex, Vector3 amplitude, float size)
    {
        var uStep = 1f / _capacity;
        for (var i = 0; i < centers.Length; i++)
        {
            var center = centers[i] * amplitude;
            var uv = new XYPair<float>((firstIndex + i + 0.5f) * uStep, 0.5f);
            var cube = vertices + i * VerticesPerCube;
            for (var v = 0; v < VerticesPerCube; v++)
                cube[v] = new MeshVertex(Location.FromVector3(center + _corners[v] * size), uv, _tangents[v]);
        }
    }


    public void Dispose()
    {
        if (_inScene) _scene.Remove(_instance);
        _instance.Dispose();
        _mesh.Dispose();
        _buffer.Dispose();
    }
}
