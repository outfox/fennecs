// SPDX-License-Identifier: MIT

using System.Numerics;
using Egodystonic.TinyFFR;
using Egodystonic.TinyFFR.Assets.Materials;
using Egodystonic.TinyFFR.Assets.Meshes;
using Egodystonic.TinyFFR.World;

namespace fennecs.demos.tinyffr.Engine;

/// <summary>A rectangle of a texture, in texture coordinates.</summary>
public readonly record struct UvRect(float U0, float V0, float U1, float V1)
{
    public static readonly UvRect Full = new(0f, 0f, 1f, 1f);

    /// <summary>One frame of a horizontal animation strip.</summary>
    public static UvRect Frame(int frame, int frames) => new((float) frame / frames, 0f, (frame + 1f) / frames, 1f);

    /// <summary>A single point of a texture, e.g. one color of a palette.</summary>
    public static UvRect Point(float u, float v) => new(u, v, u, v);
}


/// <summary>
///     Draws any number of textured quads on the 2D plane as ONE mesh in ONE draw call: this port's
///     stand-in for Godot's MultiMeshInstance2D. Fill it each frame with Begin / Add / Commit.
///     A quad picks its color or animation frame purely through its texture coordinates.
/// </summary>
public sealed class QuadBatch : IDisposable
{
    private const int VerticesPerQuad = 4;
    private const int TrianglesPerQuad = 2;

    // All quads face the camera, which looks along +Z.
    private static readonly Quaternion Facing =
        MeshVertex.CalculateTangentRotation(Direction.Right, Direction.Up, Direction.Backward);

    private readonly DemoHost _host;
    private readonly Scene _scene;
    private readonly float _depth;

    private MeshVertex[] _staging;
    private int _count;
    private int _committed;

    private DynamicVertexBuffer _buffer;
    private Mesh _mesh;
    private ModelInstance _instance;
    private int _capacity;

    public int Count => _count;


    /// <param name="layer">Draw order among the batches of a scene: higher layers are drawn later, on top.</param>
    public QuadBatch(DemoHost host, Scene scene, Material material, int layer, int capacity = 256)
    {
        _host = host;
        _scene = scene;
        _depth = -0.01f * layer;
        _staging = new MeshVertex[capacity * VerticesPerQuad];

        Allocate(capacity);
        _instance = host.Factory.ObjectBuilder.CreateModelInstance(_mesh, material);
        _instance.SetDrawOrderDeferralAmount(layer);
        scene.Add(_instance);
    }


    public void Begin() => _count = 0;


    /// <summary>Adds a quad centered on a position, rotated clockwise by an angle in radians.</summary>
    public void Add(Vector2 position, float rotation, Vector2 size, in UvRect uv)
    {
        var (sin, cos) = MathF.SinCos(rotation);
        var right = new Vector2(cos, sin) * (size.X * 0.5f);
        var down = new Vector2(-sin, cos) * (size.Y * 0.5f);
        Add(position - right - down, position + right - down, position + right + down, position - right + down, uv);
    }


    /// <summary>Adds a straight line segment of the given width.</summary>
    public void AddSegment(Vector2 from, Vector2 to, float width, in UvRect uv)
    {
        var along = to - from;
        var length = along.Length();
        if (length < 1e-4f) return;

        var side = new Vector2(-along.Y, along.X) * (width * 0.5f / length);
        Add(from - side, to - side, to + side, from + side, uv);
    }


    /// <summary>Adds a quad from its four corners: top left, top right, bottom right, bottom left.</summary>
    public void Add(Vector2 topLeft, Vector2 topRight, Vector2 bottomRight, Vector2 bottomLeft, in UvRect uv)
    {
        var vertex = _count * VerticesPerQuad;
        if (vertex + VerticesPerQuad > _staging.Length) Array.Resize(ref _staging, _staging.Length * 2);

        _staging[vertex + 0] = new MeshVertex(Camera2D.ToLocation(topLeft, _depth), new XYPair<float>(uv.U0, uv.V0), Facing);
        _staging[vertex + 1] = new MeshVertex(Camera2D.ToLocation(topRight, _depth), new XYPair<float>(uv.U1, uv.V0), Facing);
        _staging[vertex + 2] = new MeshVertex(Camera2D.ToLocation(bottomRight, _depth), new XYPair<float>(uv.U1, uv.V1), Facing);
        _staging[vertex + 3] = new MeshVertex(Camera2D.ToLocation(bottomLeft, _depth), new XYPair<float>(uv.U0, uv.V1), Facing);
        _count++;
    }


    /// <summary>Uploads the quads added since Begin. Quads left over from the previous frame are collapsed.</summary>
    public void Commit()
    {
        if (_count > _capacity) Grow(_count);

        var touched = Math.Max(_count, _committed);
        if (touched == 0) return;

        using (var lease = _buffer.BorrowVerticesSpan(false, false, ..(touched * VerticesPerQuad)))
        {
            var used = _count * VerticesPerQuad;
            _staging.AsSpan(0, used).CopyTo(lease.Span);
            lease.Span[used..].Clear();
        }

        _committed = _count;
    }


    private void Allocate(int capacity)
    {
        _capacity = capacity;
        _buffer = _host.Factory.MeshBuilder.CreateDynamicVertexBuffer(capacity * VerticesPerQuad, capacity * TrianglesPerQuad);

        using (var lease = _buffer.BorrowTrianglesSpan(false, false))
        {
            var triangles = lease.Span;
            for (var quad = 0; quad < capacity; quad++)
            {
                var v = quad * VerticesPerQuad;
                triangles[quad * 2 + 0] = new VertexTriangle(v, v + 2, v + 1);
                triangles[quad * 2 + 1] = new VertexTriangle(v, v + 3, v + 2);
            }
        }

        // Quads go anywhere on the plane, so give the mesh a bounding box that is never culled.
        _buffer.SetBoundingBox(new PositionedCuboid(4000f, Location.Origin), true);
        _mesh = _buffer.CreateMesh();
    }


    private void Grow(int needed)
    {
        var capacity = _capacity;
        while (capacity < needed) capacity *= 2;

        var oldBuffer = _buffer;
        var oldMesh = _mesh;

        Allocate(capacity);
        _instance.SetMesh(_mesh);
        _committed = 0;

        oldMesh.Dispose();
        oldBuffer.Dispose();
    }


    public void Dispose()
    {
        _scene.Remove(_instance);
        _instance.Dispose();
        _mesh.Dispose();
        _buffer.Dispose();
    }
}
