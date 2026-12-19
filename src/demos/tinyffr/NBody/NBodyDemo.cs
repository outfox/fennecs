// SPDX-License-Identifier: MIT

using Egodystonic.TinyFFR;
using Egodystonic.TinyFFR.Assets.Materials;
using Egodystonic.TinyFFR.Assets.Meshes;
using Egodystonic.TinyFFR.World;
using fennecs.demos.godot.N_Body;
using fennecs.demos.tinyffr.Engine;
using Vector2 = System.Numerics.Vector2;
using Vector4 = System.Numerics.Vector4;

namespace fennecs.demos.tinyffr.NBody;

/// <summary>
///     N-Body Problem (TinyFFR version). The Components (Components.cs) are shared with the Godot demo,
///     and the three Streams and their runners are the same code.
/// </summary>
public sealed class NBodyDemo : IDemo
{
    private const float PhysicsStep = 1f / 60f;
    private const int Hues = 64;
    private const int Fades = 8;

    // Where the five stars of a cell start out, and how likely each one is to exist at all.
    private static readonly (Vector2 Position, float SpawnChance)[] Slots =
    [
        (new(-84, 80), 1f),
        (new(21, 75), 1f),
        (new(-32, -39), 0.5f),
        (new(-34, 117), 0.3f),
        (new(36, -34), 0.2f),
    ];

    private readonly DemoHost _host;
    private readonly ResourceStack _resources = new();
    private readonly Scene _scene;
    private readonly Camera2D _camera;
    private readonly QuadBatch _trails;

    private readonly World _world = new();

    private readonly Stream<Acceleration, Body, Body> _accumulator;
    private readonly Stream<Acceleration, Velocity, Position> _integrator;
    private readonly Stream<Position, Body, StellarBody> _consolidator;
    private readonly Stream<StellarBody> _stars;

    private float _accumulatedTime;


    public NBodyDemo(DemoHost host)
    {
        _host = host;
        var factory = host.Factory;

        // Engine: a star is a quad with a color-keyed material. The key map's channels are masks, each
        // recolored per ModelInstance: red is the star's glow (its cell's color), green its white core.
        var glowMap = _resources.Track(Textures.Paint(host, 64, 64, static (u, v) =>
        {
            var falloff = Textures.Falloff(u, v);
            return new ColorVect(MathF.Pow(falloff, 1.5f), MathF.Pow(MathF.Max(0f, falloff * 1.6f - 0.6f), 3f), 0f, 0f);
        }));
        var starMaterial = _resources.Track(factory.MaterialBuilder.CreateColorKeyedMaterial(glowMap, blendOutputAlphaWithScene: true));
        var starMesh = _resources.Track(CreateUnitQuad());

        // Engine: trails sample one texel of this palette: the cell's hue across, fading out downwards.
        // Like the Godot version's trails, they are added to the picture (glow), not painted over it.
        var trailMap = _resources.Track(Textures.PaintBlended(host, Hues, Fades, static (u, v) =>
        {
            var color = ColorVect.FromHueSaturationLightness(Angle.FromFullCircleFraction(u), 0.9f, 0.6f);
            return new Vector4(color.Red, color.Green, color.Blue, 0.8f * (1f - v));
        }, glow: 1f));
        var trailMaterial = _resources.Track(factory.MaterialBuilder.CreateLightingIgnoringMaterial(trailMap));

        _scene = _resources.Track(factory.SceneBuilder.CreateScene(new ColorVect(0.012f, 0.014f, 0.03f)));
        _camera = _resources.Track(new Camera2D(host, Vector2.Zero, zoom: 0.8f, minZoom: 0.2f, maxZoom: 4f));
        _trails = _resources.Track(new QuadBatch(host, _scene, trailMaterial, layer: 1, capacity: 16384));

        // Used to accumulate all forces acting on a body from the other bodies
        // (the plain and relation Body Stream Components are backed by the same object!)
        _accumulator = _world.Query<Acceleration, Body, Body>(Match.Plain, Match.Plain, Entity.Any).Stream();

        // Used to calculate the the forces into the velocities and positions
        _integrator = _world.Query<Acceleration, Velocity, Position>(Match.Plain, Match.Plain, Match.Plain).Stream();

        // Used to copy the Position into the Body Components of the same object (plain = non-relation Component)
        _consolidator = _world.Query<Position, Body, StellarBody>(Match.Plain, Match.Plain, Match.Plain).Stream();

        _stars = _world.Query<StellarBody>().Stream();

        SpawnCells(starMesh, starMaterial, cells: 100, spacing: 400f);
        _world.GC();

        host.Present(_scene, _camera.Camera, flat: true);
    }


    public string Title => "N-BODY PROBLEM (TinyFFR Version)";

    public string Info =>
        "This demo showcases the power of fennecs Entity-Entity relations in solving a common ECS challenge: managing N:N relationships efficiently.\n\n" +
        "The renowned 3-Body-Problem demonstrates that even slight variations in initial conditions can lead to dramatically different and chaotic outcomes in systems with three or more interacting bodies.\n\n" +
        "With fennecs, multiple Entities can interact with each other seamlessly, enabling complex behaviors such as flocking, leader-following, and grouping by spheres of influence. The framework achieves this while maintaining good cache coherence, memory locality, and favorable iteration order.\n\n" +
        "Each colored cluster represents a small, self-contained clique where 2, 3, 4, or 5 stars (Entities) have relationships with all other Entities within the same group, forming a distinct Archetype.\n\n" +
        "All simulations coexist harmoniously and interactions are driven by the same runner passed to a single Query, ensuring each Entity is processed exactly once for each other Entity it interacts with. The two other Queries then simply integrate the calculated forces into movement and position.\n\n" +
        "Use right or middle mouse button to pan, and the mouse wheel to zoom.";

    public string Stats => $"{_stars.Count:N0} entities";


    public void Update(float dt)
    {
        _camera.Update(dt);

        // Like Godot's _PhysicsProcess, the simulation advances in fixed steps.
        _accumulatedTime = MathF.Min(_accumulatedTime + dt, PhysicsStep * 4f);
        while (_accumulatedTime >= PhysicsStep)
        {
            _accumulatedTime -= PhysicsStep;
            PhysicsProcess(PhysicsStep);
        }

        DrawTrails();
    }


    private void PhysicsProcess(float delta)
    {
        // Clear all forces
        _accumulator.Blit(new Acceleration());

        // Accumulate all forces (we have only 1 attractor stream, this will enumerate each sun 3 times)
        _accumulator.For((ref Acceleration acc, ref Body self, ref Body attractor) =>
        {
            if (self == attractor) return; // (we are not attracted to ourselves)

            var distanceSquared = MathF.Max(0.001f, MathF.Pow(Vector2.DistanceSquared(attractor.position, self.position), 0.75f) / 100000f);
            var direction = Vector2.Normalize(attractor.position - self.position);
            acc.Value += direction * attractor.mass / distanceSquared / self.mass;

            // Just a pinch of dark matter to keep things together a bit more
            acc.Value -= self.position * 0.005f / self.mass;
        });

        // Integrate accelerations, velocities, and positions
        _integrator.For(
        uniform: delta,
        action: static (float dt, ref Acceleration accel, ref Velocity velocity, ref Position position) =>
        {
            velocity.Value += dt * accel.Value;
            position.Value += dt * velocity.Value;
        });

        // Copy the Position back to the Body Components of the same object
        // (the plain and relation Components are backed by the same instances of Body!)
        _consolidator.For((ref Position position, ref Body body, ref StellarBody star) =>
        {
            body.position = position.Value;

            var world = star.ToWorld(position.Value);
            star.Instance.SetPosition(Camera2D.ToLocation(world));
            star.Record(world);
        });
    }


    // Engine: every trail segment becomes a quad in one shared batch, uploaded in a single call.
    private void DrawTrails()
    {
        _trails.Begin();

        _stars.For(_trails, static (QuadBatch batch, ref StellarBody star) =>
        {
            if (star.TrailCount > 0)
                batch.AddSegment(star.Current, star.Trail[star.TrailHead], 8f * star.Scale, UvRect.Point(star.Hue, 0f));

            for (var i = 0; i < star.TrailCount - 1; i++)
            {
                var from = star.Trail[(star.TrailHead - i + StellarBody.TrailLength) % StellarBody.TrailLength];
                var to = star.Trail[(star.TrailHead - i - 1 + StellarBody.TrailLength) % StellarBody.TrailLength];
                var age = (i + 0.5f) / StellarBody.TrailLength;
                batch.AddSegment(from, to, 8f * star.Scale, UvRect.Point(star.Hue, age));
            }
        });

        _trails.Commit();
    }


    private void SpawnCells(Mesh starMesh, Material starMaterial, int cells, float spacing)
    {
        var random = Random.Shared;
        var dimension = (int) MathF.Ceiling(MathF.Sqrt(cells));
        var clique = new List<(Entity Entity, Body Body)>();

        for (var cell = 0; cell < cells; cell++)
        {
            // The cells are arranged as a slightly sheared grid.
            var origin = new Vector2(cell % dimension - dimension * 0.5f, (float) cell / dimension - dimension * 0.5f) * spacing;

            // Additional scaling to make it look more organic
            var scale = random.NextSingle() + 0.3f;

            var hue = origin.X / 1300f + origin.Y / 700f;
            hue -= MathF.Floor(hue);
            var color = ColorVect.FromHueSaturationLightness(Angle.FromFullCircleFraction(hue), 0.9f, 0.6f);

            clique.Clear();
            foreach (var (slot, spawnChance) in Slots)
            {
                if (random.NextSingle() > spawnChance) continue;

                var mass = random.NextSingle() * 0.5f + 0.75f;
                var body = new Body { position = slot, mass = mass };

                var size = 56f * mass * mass * scale * Camera2D.UnitsPerPixel;
                var instance = _host.Factory.ObjectBuilder.CreateModelInstance(
                    starMesh, starMaterial, Camera2D.ToLocation(origin + slot * scale), initialScaling: new Vect(size));
                instance.SetKeyedMaterialColor(ColorChannel.R, color);
                instance.SetKeyedMaterialColor(ColorChannel.G, new ColorVect(1f, 1f, 1f));
                instance.SetDrawOrderDeferralAmount(2);
                _scene.Add(instance);

                var entity = _world.Spawn();
                entity.Add(new StellarBody { Instance = instance, Origin = origin, Scale = scale, Hue = hue });
                entity.Add(new Position { Value = slot });
                entity.Add(body);
                entity.Add(new Velocity { Value = new((random.NextSingle() - 0.5f) * 100f, (random.NextSingle() - 0.5f) * 100f) });
                entity.Add(new Acceleration { Value = new(0, 0) });

                clique.Add((entity, body));
            }

            // Add all attractor relations to each Entity of the cell, including the Entity itself, so
            // that the whole star system ends up in one Archetype. Not strictly necessary, but it improves
            // cache coherence at the cost of one reference compare and one stored pointer per Entity.
            foreach (var (entity, _) in clique)
            foreach (var (sibling, siblingBody) in clique)
                entity.Add(siblingBody, sibling);
        }
    }


    // Engine: a 1x1 quad facing the camera, built by hand because it needs to be a plain Mesh.
    private Mesh CreateUnitQuad()
    {
        var facing = MeshVertex.CalculateTangentRotation(Direction.Right, Direction.Up, Direction.Backward);
        ReadOnlySpan<MeshVertex> vertices =
        [
            new(new Location(0.5f, 0.5f, 0f), new XYPair<float>(0f, 0f), facing),
            new(new Location(-0.5f, 0.5f, 0f), new XYPair<float>(1f, 0f), facing),
            new(new Location(-0.5f, -0.5f, 0f), new XYPair<float>(1f, 1f), facing),
            new(new Location(0.5f, -0.5f, 0f), new XYPair<float>(0f, 1f), facing),
        ];
        ReadOnlySpan<VertexTriangle> triangles = [new(0, 2, 1), new(0, 3, 2)];
        return _host.Factory.MeshBuilder.CreateFromVertices(vertices, triangles);
    }


    public void Dispose()
    {
        _host.Unpresent();

        // The engine objects are not garbage collected: release each star's ModelInstance.
        _stars.For(_scene, static (Scene scene, ref StellarBody star) =>
        {
            scene.Remove(star.Instance);
            star.Instance.Dispose();
        });

        _resources.Dispose();
        _world.Dispose();
    }
}
