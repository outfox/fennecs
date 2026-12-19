// SPDX-License-Identifier: MIT

using System.Numerics;
using Egodystonic.TinyFFR;
using Egodystonic.TinyFFR.World;
using fennecs.demos.tinyffr.Engine;

namespace fennecs.demos.tinyffr.Battleships;

/// <summary>
///     Battleships (TinyFFR version). The systems are the Godot demo's, line for line where the engine
///     allows; only the drawing differs: there is no scene tree here, so ships and guns are plain
///     objects, and every sprite on screen is a quad in one of a handful of batches.
/// </summary>
internal sealed class BattleShipsDemo : IDemo
{
    public readonly World World = new();

    // Systems are just cached Streams plus methods — no scheduler needed.
    // The Wreck tag partitions the fleet: fighting ships in one stream,
    // sinking hulls in the other.
    private readonly Stream<Ship, MotionState> _ships;
    private readonly Stream<Ship, MotionState> _wrecks;
    private readonly Stream<Gun> _guns;
    private readonly Stream<Projectile> _shells;
    private readonly Stream<Vfx> _vfx;

    // One batch per sprite strip: thousands of shells and explosions cost
    // one draw call each, and add no engine objects at all.
    private readonly List<QuadBatch> _batches = [];
    private readonly QuadBatch _markers;
    private readonly QuadBatch[] _hulls;
    private readonly QuadBatch[] _turrets;
    private readonly QuadBatch _tracers;
    private readonly QuadBatch _flashes;
    private readonly QuadBatch _hits;
    private readonly QuadBatch _smoke;
    private readonly QuadBatch _gunSmoke;
    private readonly QuadBatch _splashes;
    private readonly QuadBatch _explosions;

    private readonly SpriteStrip _markerStrip;
    private readonly SpriteStrip[] _hullStrips;
    private readonly SpriteStrip[] _turretStrips;
    private readonly SpriteStrip _tracerStrip;
    private readonly SpriteStrip _flashStrip;
    private readonly SpriteStrip _hitStrip;
    private readonly SpriteStrip _smokeStrip;
    private readonly SpriteStrip _explosionStrip;

    // Per-frame orthogonal view of the live fleet (contiguous per-field
    // arrays + spatial hash), shared by targeting, avoidance, collision,
    // and objective control.
    private readonly FleetIndex _fleet = new();

    // Beyond this, turrets don't even track a target.
    private const float AcquisitionRange = 1800f;

    // Shell tracers fade in and out in this many baked steps.
    private const int TracerFades = 4;

    // Sinking hulls fade out in this many baked steps.
    private const int HullFades = 8;

    private readonly DemoHost _host;
    private readonly ResourceStack _resources = new();
    private readonly Camera2D _camera;

    private readonly List<Admiralty> _admiralties =
    [
        new("Red", 0, new Vector2(-5178, -3708), new Vector3(1f, 0.594f, 0.583f)),
        new("Green", 1, new Vector2(3788, -3532), new Vector3(0f, 0.875f, 0.19f)),
        new("Blue", 2, new Vector2(2016, 2691), new Vector3(0.671f, 0.694f, 1f)),
    ];

    private readonly List<Objective> _objectives =
    [
        new("Alpha", new Vector2(-1520, -3559)),
        new("Bravo", new Vector2(-3869, 481)),
        new("Charlie", new Vector2(-2283, 3080)),
        new("Delta", new Vector2(4638, -74)),
        new("Echo", new Vector2(1895, -1551)),
        new("Foxtrot", new Vector2(0, 0)),
    ];

    private readonly Dictionary<Admiralty, int> _presence = [];

    private float _time;


    public BattleShipsDemo(DemoHost host)
    {
        _host = host;

        _ships = World.Query<Ship, MotionState>().Not<Wreck>().Stream();
        _wrecks = World.Query<Ship, MotionState>().Has<Wreck>().Stream();
        _guns = World.Query<Gun>().Stream();
        _shells = World.Query<Projectile>().Stream();
        _vfx = World.Query<Vfx>().Stream();

        foreach (var admiralty in _admiralties) admiralty.Objectives.AddRange(_objectives);

        // Engine: Godot tints (modulate) and fades sprites as it draws them. Here, each variation is
        // baked into its texture as one frame of a strip, and picked through texture coordinates.
        const string sprites = "Battleships/";
        var factions = _admiralties.Count;

        // Flat colors for map markers: neutral gray, then one per faction, then white.
        _markerStrip = Sprites.PaintStrip(host, _resources, 4, 4, factions + 2, (progress, _, _) =>
        {
            var frame = (int) MathF.Round(progress * (factions + 2));
            if (frame == 0) return new Vector4(0.5f, 0.55f, 0.6f, 0.25f);
            if (frame > factions) return new Vector4(1f, 1f, 1f, 0.7f);
            return new Vector4(_admiralties[frame - 1].Color, 0.55f);
        });

        // Hulls wear their faction's color; the further frames are the same hull going under.
        _hullStrips = new SpriteStrip[factions];
        for (var i = 0; i < factions; i++)
        {
            var livery = new Vector4(_admiralties[i].Color, 1f);
            _hullStrips[i] = Sprites.LoadVariants(host, _resources, sprites + "ship_large_body.png", HullFades, (progress, color) =>
                color * livery * Vector4.Lerp(Vector4.One, new Vector4(0.3f, 0.28f, 0.26f, 0f), progress));
        }

        _turretStrips =
        [
            Sprites.LoadStrip(host, _resources, sprites + "ship_gun_huge.png", 1),
            Sprites.LoadStrip(host, _resources, sprites + "ship_gun_red.png", 1),
            Sprites.LoadStrip(host, _resources, sprites + "ship_gun_dual_gray.png", 1),
        ];

        // Textureless glowing tracer: faction color with a white-hot core, in several stages of fading.
        _tracerStrip = Sprites.PaintStrip(host, _resources, 32, 16, factions * TracerFades, (progress, u, v) =>
        {
            var frame = (int) MathF.Round(progress * factions * TracerFades);
            var color = Vector3.Lerp(_admiralties[frame / TracerFades].Color, Vector3.One, 0.4f);
            var fade = (frame % TracerFades + 1f) / TracerFades;

            var distance = MathF.Sqrt((u * 2f - 1f) * (u * 2f - 1f) + (v * 2f - 1f) * (v * 2f - 1f));
            var glow = MathF.Pow(MathF.Max(0f, 1f - distance), 1.5f);
            var core = MathF.Pow(MathF.Max(0f, 1f - distance * 1.6f), 3f);
            return new Vector4(color * 1.5f + new Vector3(core), fade * glow);
        }, glow: 1f);

        // Fire is added to the picture (as with blend_add in the Godot version), smoke covers it.
        _hitStrip = Sprites.LoadStrip(host, _resources, sprites + "Projectiles/sheet_expl_05.png", 24, glow: 1f);
        _flashStrip = Sprites.LoadStrip(host, _resources, sprites + "Projectiles/sheet_rotated_muzzle2.png", 24, glow: 1f);
        _explosionStrip = Sprites.LoadStrip(host, _resources, sprites + "Projectiles/sheet_expl_09.png", 32, glow: 1f);

        // Smoke and Splash share the puff sheet, tinted differently, thinning out as they age.
        const string puffs = sprites + "Projectiles/sheet_puff_smoke_01.png";
        _smokeStrip = Sprites.LoadStrip(host, _resources, puffs, 32, static (progress, color) =>
            color * new Vector4(0.22f, 0.21f, 0.2f, 0.7f * (1f - progress)));
        var gunSmokeStrip = Sprites.LoadStrip(host, _resources, puffs, 32, static (progress, color) =>
            color * new Vector4(0.85f, 0.85f, 0.88f, 0.45f * (1f - progress)));
        var splashStrip = Sprites.LoadStrip(host, _resources, puffs, 32, static (progress, color) =>
            color * new Vector4(0.8f, 0.9f, 1f, 0.8f * (1f - progress)));

        var scene = _resources.Track(host.Factory.SceneBuilder.CreateScene(new ColorVect(0.07f, 0.2f, 0.33f)));

        // The whole theatre of war fits the screen at first; zoom in to watch a broadside up close.
        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        var zoom = host.Options.TryGetValue("zoom", out var zoomOption) ? float.Parse(zoomOption, invariant) : 0.14f;
        var center = new Vector2(-250f, -300f);
        if (host.Options.TryGetValue("center", out var centerOption))
        {
            var xy = centerOption.Split(',');
            center = new Vector2(float.Parse(xy[0], invariant), float.Parse(xy[1], invariant));
        }
        _camera = _resources.Track(new Camera2D(host, center, zoom, minZoom: 0.08f, maxZoom: 3f));

        // Engine: batches are drawn in layer order, so the fleet sails under its own gunsmoke.
        var layer = 0;
        _markers = Batch(_markerStrip);
        _hulls = [.. _hullStrips.Select(Batch)];
        _turrets = [.. _turretStrips.Select(Batch)];
        _tracers = Batch(_tracerStrip);
        _hits = Batch(_hitStrip);
        _flashes = Batch(_flashStrip);
        _smoke = Batch(_smokeStrip);
        _gunSmoke = Batch(gunSmokeStrip);
        _splashes = Batch(splashStrip);
        _explosions = Batch(_explosionStrip);

        host.Present(scene, _camera.Camera, flat: true);
        return;

        QuadBatch Batch(SpriteStrip strip)
        {
            var batch = _resources.Track(new QuadBatch(host, scene, strip.Material, layer++));
            _batches.Add(batch);
            return batch;
        }
    }


    public string Title => "BATTLESHIPS (TinyFFR Version)";

    public string Info =>
        "Three admiralties fight over six objectives. Everything afloat is a fennecs Entity.\n\n" +
        "Ships and their turrets are plain objects stored as Components, each turret an Entity of its own. A Wreck tag re-sorts a sinking ship out of the combat Queries and into the system that lets it drift and go under.\n\n" +
        "Shells and effects are pure data: thousands of them live only in the World, spawned and despawned from inside the runners (which defers the structural changes until the runner is done).\n\n" +
        "Each frame, Stream.Raw copies the fleet block-wise into flat arrays with a spatial hash, shared by targeting, collision avoidance, hit detection and objective control.\n\n" +
        "Every sprite is a quad in one of a few batches, each batch one draw call.\n\n" +
        "Use right or middle mouse button to pan, and the mouse wheel to zoom.";

    public string Stats
    {
        get
        {
            var scores = string.Join("   ", _admiralties.Select(a => $"{a.Name} {a.Score}"));
            return $"Ships {_ships.Count}  Shells {_shells.Count}  Effects {_vfx.Count}\n{scores}";
        }
    }


    public void Update(float dt)
    {
        _time += dt;
        _camera.Update(dt);

        foreach (var admiralty in _admiralties) admiralty.Process(this, dt);

        _fleet.Rebuild(_ships);
        AcquireTargets();

        foreach (var batch in _batches) batch.Begin();

        // Shells and effects spawned inside these runners are deferred
        // automatically and materialize when each runner's scope closes.
        SteerShips(dt);
        DriftWrecks(dt);
        LayGuns(dt);
        FlyShells(dt);
        AgeAndRenderVfx(dt);

        UpdateObjectives(dt);

        DrawFleet();
        DrawMarkers();

        foreach (var batch in _batches) batch.Commit();
    }


    // Fire control: each ship designates its nearest enemy once per frame,
    // and every turret aboard trains on that designation. The spatial hash
    // narrows the search to the cells within acquisition range.
    private void AcquireTargets()
    {
        for (var i = 0; i < _fleet.Count; i++)
        {
            var best = -1;
            var bestSq = AcquisitionRange * AcquisitionRange;
            foreach (var j in _fleet.Nearby(_fleet.Positions[i], AcquisitionRange))
            {
                if (_fleet.Factions[j] == _fleet.Factions[i]) continue;
                var ds = Vector2.DistanceSquared(_fleet.Positions[i], _fleet.Positions[j]);
                if (ds >= bestSq) continue;
                bestSq = ds;
                best = j;
            }
            _fleet.Nodes[i].TargetIndex = best;
        }
    }


    // 1) Every ship holds a drifting station around the fleet objective,
    //    wanders a little, and shies away from anyone too close.
    private void SteerShips(float dt)
    {
        _ships.For((this, dt), static (u, ref ship, ref motion) =>
        {
            var (demo, step) = u;

            var desired = motion.Course;
            var objective = ship.Faction.FleetObjective;
            if (objective != null)
            {
                ship.OrbitAngle += ship.OrbitSpeed * step;
                var op = objective.Position;
                var station = new Vector2(
                    op.X + MathF.Cos(ship.OrbitAngle) * ship.OrbitRadius,
                    op.Y + MathF.Sin(ship.OrbitAngle) * ship.OrbitRadius);
                var to = station - motion.Position;
                desired = MathF.Atan2(to.Y, to.X);
            }

            // A lazy hand on the wheel breaks up straight lines.
            desired += MathF.Sin(demo._time * ship.WanderFrequency + ship.WanderPhase) * 0.3f;

            // Keep formation with friends; merely avoid scraping hulls with
            // enemies — fleets should close to brawling range, not stand off.
            var fleet = demo._fleet;
            var avoid = Vector2.Zero;
            var crowding = 0f;
            foreach (var j in fleet.Nearby(motion.Position, (ship.Radius + fleet.MaxRadius) * 4.5f))
            {
                if (fleet.Nodes[j] == ship) continue;
                var friendly = fleet.Factions[j] == ship.Faction;
                var away = motion.Position - fleet.Positions[j];
                var range = (ship.Radius + fleet.Radii[j]) * (friendly ? 4.5f : 2.2f);
                var distSq = away.LengthSquared();
                if (distSq >= range * range || distSq < 1e-3f) continue;
                var dist = MathF.Sqrt(distSq);
                var weight = 1f - dist / range;
                avoid += away / dist * weight;
                if (friendly) crowding += weight;
            }

            if (avoid != Vector2.Zero)
            {
                var heading = new Vector2(MathF.Cos(desired), MathF.Sin(desired)) + avoid * 2.5f;
                desired = MathF.Atan2(heading.Y, heading.X);
            }

            var diff = MathEx.Wrap(desired - motion.Course, -MathF.PI, MathF.PI);
            motion.Course += Math.Clamp(diff, -ship.TurnRate * step, ship.TurnRate * step);

            // Ships bleed speed in hard turns, ease off a little in a crowd of
            // friends, and surge back on open water.
            var throttle = 1f - 0.5f * MathF.Min(1f, MathF.Abs(diff) / MathF.PI);
            throttle *= Math.Clamp(1f - crowding * 0.25f, 0.55f, 1f);
            motion.Speed = MathEx.MoveToward(motion.Speed, ship.Speed * throttle, ship.Speed * 2f * step);

            var dir = new Vector2(MathF.Cos(motion.Course), MathF.Sin(motion.Course));
            motion.Position += motion.Speed * step * dir;

            ship.CurrentVelocity = dir * motion.Speed;
            ship.GlobalPosition = motion.Position;
            ship.Rotation = motion.Course;

            // Wounded ships trail smoke from the stern.
            if (ship.Health <= ship.MaxHealth / 2)
            {
                ship.SmokeTimer -= step;
                if (ship.SmokeTimer <= 0f)
                {
                    var rand = Random.Shared;
                    var severity = 1f - (float) ship.Health / ship.MaxHealth;
                    ship.SmokeTimer = float.Lerp(0.5f, 0.12f, severity);
                    demo.World.Spawn().Add(new Vfx
                    {
                        Kind = VfxKind.Smoke,
                        Position = motion.Position - dir * (ship.Radius * 0.9f),
                        Velocity = -dir * motion.Speed * 0.1f + new Vector2(rand.NextSingle() * 12f - 6f, rand.NextSingle() * 12f - 6f),
                        Rotation = rand.NextSingle() * MathF.Tau,
                        Spin = rand.NextSingle() - 0.5f,
                        Scale = ship.Radius * 0.5f,
                        Growth = 16f,
                        Lifetime = 1.2f + rand.NextSingle(),
                    });
                }
            }
        });
    }


    // 1b) Wrecks are out of the fight but not out of the water: they coast
    //     on their last heading, slowly losing way as they settle. Once a
    //     wreck has gone under, its Entity is despawned.
    private void DriftWrecks(float dt)
    {
        _wrecks.For(dt, static (step, in entity, ref ship, ref motion) =>
        {
            motion.Speed *= MathF.Exp(-0.9f * step);
            var dir = new Vector2(MathF.Cos(motion.Course), MathF.Sin(motion.Course));
            motion.Position += motion.Speed * step * dir;

            ship.CurrentVelocity = dir * motion.Speed;
            ship.GlobalPosition = motion.Position;

            ship.SinkTime += step;
            if (ship.SinkTime >= Ship.SinkDuration) entity.Despawn();
        });
    }


    // 2) Turrets traverse within their mounted arc at finite speed, lead
    //    their target, and fire only once the barrel has come to bear.
    private void LayGuns(float dt)
    {
        _guns.For((this, dt), static (u, ref gun) =>
        {
            var (demo, step) = u;

            var ship = gun.OwnerShip;
            if (ship.Sinking) return;

            gun.Cooldown = MathF.Max(0f, gun.Cooldown - step);

            // The barrel kicks back on firing and eases home.
            gun.Recoil = MathF.Max(0f, gun.Recoil - step * 3f);
            gun.Offset = gun.BaseOffset - new Vector2(5f * gun.Recoil * gun.Recoil, 0f);

            // The ship's designated target, if this gun can reach it.
            var fleet = demo._fleet;
            var idx = ship.TargetIndex;
            var found = idx >= 0 && idx < fleet.Count;
            var targetPosition = Vector2.Zero;
            var targetVelocity = Vector2.Zero;
            var bestSq = 0f;
            var origin = gun.GlobalPosition;
            if (found)
            {
                targetPosition = fleet.Positions[idx];
                targetVelocity = fleet.Velocities[idx];
                var dx = targetPosition.X - origin.X;
                var dy = targetPosition.Y - origin.Y;
                bestSq = dx * dx + dy * dy;
                found = bestSq < gun.Range * gun.Range;
            }

            var restAngle = ship.Rotation + gun.MountRotation;
            float goal;
            if (found)
            {
                // Lead the target: shells are slow, ships are not.
                var distance = MathF.Sqrt(bestSq);
                var predicted = targetPosition + targetVelocity * (distance / gun.BulletSpeed);
                goal = MathF.Atan2(predicted.Y - origin.Y, predicted.X - origin.X);
            }
            else
            {
                goal = restAngle; // train back to rest
            }

            var arcLocal = Math.Clamp(MathEx.Wrap(goal - restAngle, -MathF.PI, MathF.PI), gun.FiringArc.X, gun.FiringArc.Y);
            var traverse = MathEx.Wrap(restAngle + arcLocal - gun.GlobalRotation, -MathF.PI, MathF.PI);
            gun.Rotation += Math.Clamp(traverse, -gun.Turning * step, gun.Turning * step);

            if (!found || gun.Cooldown > 0f) return;

            // Hold fire until the barrel actually bears on the target.
            var offTarget = MathF.Abs(MathEx.Wrap(goal - gun.GlobalRotation, -MathF.PI, MathF.PI));
            if (offTarget > 0.1f) return;

            gun.Cooldown = gun.ReloadTime * (0.8f + 0.4f * Random.Shared.NextSingle());
            gun.Recoil = 1f;
            demo.FireGun(gun, ship, MathF.Sqrt(bestSq));
        });
    }


    private void FireGun(Gun gun, Ship ship, float distance)
    {
        var rand = Random.Shared;
        var spread = float.DegreesToRadians(gun.SpreadDegrees);
        var barrels = Math.Max(1, gun.Muzzles.Length);

        for (var barrel = 0; barrel < barrels; barrel++)
        {
            var position = gun.Muzzles.Length > 0
                ? gun.ToGlobal(gun.Muzzles[barrel])
                : gun.ToGlobal(new Vector2(gun.BarrelLength, 0f));

            var angle = gun.GlobalRotation + (rand.NextSingle() * 2f - 1f) * spread;
            var speed = gun.BulletSpeed * (0.95f + 0.1f * rand.NextSingle());

            // Ranging error: shells fall short or sail long, bracketing the
            // target with splashes the way a real salvo would.
            var life = distance / speed * (0.9f + 0.25f * rand.NextSingle());

            var velocity = new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * speed;

            World.Spawn().Add(new Projectile
            {
                Position = position,
                Velocity = velocity,
                Life = life,
                MaxLife = life,
                Damage = gun.Damage,
                Faction = ship.Faction,
            });

            World.Spawn().Add(new Vfx
            {
                Kind = VfxKind.MuzzleFlash,
                Position = position,
                Velocity = ship.CurrentVelocity,
                Rotation = angle,
                Scale = 22f + rand.NextSingle() * 8f,
                Lifetime = 0.18f,
            });

            if (rand.NextSingle() < 0.6f)
            {
                World.Spawn().Add(new Vfx
                {
                    Kind = VfxKind.GunSmoke,
                    Position = position,
                    Velocity = ship.CurrentVelocity * 0.6f + velocity * 0.03f,
                    Rotation = rand.NextSingle() * MathF.Tau,
                    Spin = rand.NextSingle() - 0.5f,
                    Scale = 10f,
                    Growth = 18f,
                    Lifetime = 0.8f + rand.NextSingle() * 0.6f,
                });
            }
        }
    }


    // 3) Shells fly, hit, or fall into the sea — and every one draws itself
    //    as a single tracer quad in the batch.
    private void FlyShells(float dt)
    {
        _shells.For((this, dt), static (u, in entity, ref shell) =>
        {
            var (demo, step) = u;

            shell.Position += shell.Velocity * step;
            shell.Life -= step;

            if (shell.Life <= 0f)
            {
                // Fell in the water — a miss still tells a story.
                demo.AddSplash(shell.Position);
                entity.Despawn();
                return;
            }

            var fleet = demo._fleet;
            foreach (var j in fleet.Nearby(shell.Position, fleet.MaxRadius))
            {
                if (fleet.Factions[j] == shell.Faction) continue;
                var target = fleet.Nodes[j];
                if (target.Sinking) continue;
                if (Vector2.DistanceSquared(shell.Position, fleet.Positions[j]) > fleet.Radii[j] * fleet.Radii[j]) continue;

                target.TakeDamage(shell.Damage);
                demo.AddHit(shell.Position);
                entity.Despawn();
                return;
            }

            // A quad stretched along the flight path, fading in at the muzzle
            // and out as the shell falls.
            var heading = MathF.Atan2(shell.Velocity.Y, shell.Velocity.X);
            var fade = MathF.Min(shell.Life * 4f, 1f) * MathF.Min((shell.MaxLife - shell.Life) * 6f + 0.2f, 1f);
            var frame = shell.Faction.Index * TracerFades + Math.Clamp((int) (fade * TracerFades), 0, TracerFades - 1);
            demo._tracers.Add(shell.Position, heading, new Vector2(30f, 8f), UvRect.Frame(frame, demo._tracerStrip.Frames));
        });
    }


    // 4) Effects age, drift, grow, and despawn; each visible one becomes a
    //    quad in its family's batch, showing the frame of its strip that
    //    matches its age.
    private void AgeAndRenderVfx(float dt)
    {
        _vfx.For((this, dt), static (u, in entity, ref fx) =>
        {
            var (demo, step) = u;

            fx.Age += step;
            if (fx.Age >= fx.Lifetime)
            {
                entity.Despawn();
                return;
            }

            if (fx.Age < 0f) return; // still on its fuse

            fx.Position += fx.Velocity * step;
            fx.Rotation += fx.Spin * step;
            fx.Scale += fx.Growth * step;

            var progress = fx.Age / fx.Lifetime;
            var size = new Vector2(fx.Scale, fx.Scale);

            switch (fx.Kind)
            {
                case VfxKind.MuzzleFlash:
                    demo._flashes.Add(fx.Position, fx.Rotation, new Vector2(fx.Scale * 1.5f, fx.Scale), demo._flashStrip.At(progress));
                    break;

                case VfxKind.Hit:
                    demo._hits.Add(fx.Position, fx.Rotation, size, demo._hitStrip.At(progress));
                    break;

                case VfxKind.Explosion:
                    demo._explosions.Add(fx.Position, fx.Rotation, size, demo._explosionStrip.At(progress));
                    break;

                case VfxKind.GunSmoke:
                    demo._gunSmoke.Add(fx.Position, fx.Rotation, size, demo._smokeStrip.At(progress));
                    break;

                case VfxKind.Splash:
                    demo._splashes.Add(fx.Position, fx.Rotation, size, demo._smokeStrip.At(progress));
                    break;

                default:
                    demo._smoke.Add(fx.Position, fx.Rotation, size, demo._smokeStrip.At(progress));
                    break;
            }
        });
    }


    internal void AddHit(Vector2 position)
    {
        var rand = Random.Shared;
        World.Spawn().Add(new Vfx
        {
            Kind = VfxKind.Hit,
            Position = position,
            Rotation = rand.NextSingle() * MathF.Tau,
            Scale = 20f + rand.NextSingle() * 14f,
            Growth = 30f,
            Lifetime = 0.4f + rand.NextSingle() * 0.2f,
        });
    }


    internal void AddSplash(Vector2 position)
    {
        var rand = Random.Shared;
        World.Spawn().Add(new Vfx
        {
            Kind = VfxKind.Splash,
            Position = position,
            Rotation = rand.NextSingle() * MathF.Tau,
            Spin = (rand.NextSingle() - 0.5f) * 2f,
            Scale = 8f + rand.NextSingle() * 10f,
            Growth = 26f,
            Lifetime = 0.6f + rand.NextSingle() * 0.5f,
        });
    }


    // A kill is an event: main blast, secondaries marching down the hull on
    // staggered fuses, and a smoke column that outlives the wreck.
    internal void OnShipSunk(Ship ship)
    {
        var rand = Random.Shared;
        var position = ship.GlobalPosition;
        var along = new Vector2(MathF.Cos(ship.Rotation), MathF.Sin(ship.Rotation));

        World.Spawn().Add(new Vfx
        {
            Kind = VfxKind.Explosion,
            Position = position,
            Rotation = rand.NextSingle() * MathF.Tau,
            Scale = ship.Radius * 3f,
            Growth = ship.Radius,
            Lifetime = 0.9f,
        });

        var secondaries = 2 + (int) (ship.Radius / 15f);
        for (var i = 0; i < secondaries; i++)
        {
            var offset = along * ((rand.NextSingle() * 2f - 1f) * ship.Radius)
                + new Vector2(-along.Y, along.X) * ((rand.NextSingle() * 2f - 1f) * ship.Radius * 0.3f);
            World.Spawn().Add(new Vfx
            {
                Kind = VfxKind.Explosion,
                Position = position + offset,
                Velocity = ship.CurrentVelocity * 0.3f,
                Rotation = rand.NextSingle() * MathF.Tau,
                Scale = ship.Radius * (1f + rand.NextSingle()),
                Growth = ship.Radius * 0.5f,
                Age = -(0.1f + rand.NextSingle() * 0.8f),
                Lifetime = 0.6f + rand.NextSingle() * 0.3f,
            });
        }

        for (var i = 0; i < 5; i++)
        {
            World.Spawn().Add(new Vfx
            {
                Kind = VfxKind.Smoke,
                Position = position + new Vector2(rand.NextSingle() * 2f - 1f, rand.NextSingle() * 2f - 1f) * ship.Radius * 0.5f,
                Velocity = new Vector2(rand.NextSingle() * 16f - 8f, rand.NextSingle() * 16f - 18f),
                Rotation = rand.NextSingle() * MathF.Tau,
                Spin = rand.NextSingle() - 0.5f,
                Scale = ship.Radius * 0.8f,
                Growth = 22f,
                Age = -rand.NextSingle() * 1.2f,
                Lifetime = 2.5f + rand.NextSingle() * 1.5f,
            });
        }
    }


    // 5) Flag capture: each objective tracks faction dominance within its radius.
    private void UpdateObjectives(float dt)
    {
        foreach (var objective in _objectives)
        {
            _presence.Clear();
            var op = objective.Position;
            var total = 0;
            foreach (var j in _fleet.Nearby(op, objective.Radius))
            {
                var faction = _fleet.Factions[j];
                var dx = _fleet.Positions[j].X - op.X;
                var dy = _fleet.Positions[j].Y - op.Y;
                if (dx * dx + dy * dy > objective.Radius * objective.Radius) continue;
                _presence.TryGetValue(faction, out var count);
                _presence[faction] = count + 1;
                total++;
            }

            Admiralty? leader = null;
            var leaderCount = 0;
            foreach (var (faction, count) in _presence)
            {
                if (count > leaderCount)
                {
                    leaderCount = count;
                    leader = faction;
                }
            }

            // Strict majority required — contested objectives stall the timer.
            if (leader != null && leaderCount > total - leaderCount && objective.Controller != leader)
            {
                objective.Timer += dt;
                if (objective.Timer >= Objective.CaptureTime)
                {
                    objective.Controller = leader;
                    objective.Timer = 0f;
                    leader.Score++;
                }
            }
            else
            {
                objective.Timer = MathF.Max(0f, objective.Timer - dt);
            }
        }
    }


    // Engine: hulls and turrets are quads like everything else. Fighting ships show the first frame
    // of their faction's hull strip; wrecks step through the rest of it as they go under.
    private void DrawFleet()
    {
        _ships.For(this, static (demo, ref ship, ref _) =>
        {
            var strip = demo._hullStrips[ship.Faction.Index];
            demo._hulls[ship.Faction.Index].Add(ship.ToGlobal(new Vector2(0f, -1f)), ship.Rotation, strip.FrameSize, strip.At(0f));
        });

        _wrecks.For(this, static (demo, ref ship, ref _) =>
        {
            // The same quadratic ease-in as the tween of the Godot version.
            var sunk = ship.SinkTime / Ship.SinkDuration;
            sunk *= sunk;

            var strip = demo._hullStrips[ship.Faction.Index];
            var size = strip.FrameSize * float.Lerp(1f, 0.85f, sunk);
            demo._hulls[ship.Faction.Index].Add(ship.ToGlobal(new Vector2(0f, -1f)), ship.Rotation, size, strip.At(sunk));
        });

        _guns.For(this, static (demo, ref gun) =>
        {
            var kind = (int) gun.Kind;
            var rotation = gun.GlobalRotation;
            demo._turrets[kind].Add(gun.ToGlobal(gun.Offset), rotation, demo._turretStrips[kind].FrameSize, UvRect.Full);
        });
    }


    // Engine: objectives are rings in their controller's color, with a white arc while being
    // captured; each admiralty's home waters are marked by a small ring.
    private void DrawMarkers()
    {
        var white = _markerStrip.Center(_markerStrip.Frames - 1);

        foreach (var objective in _objectives)
        {
            var frame = objective.Controller == null ? 0 : objective.Controller.Index + 1;
            DrawArc(objective.Position, objective.Radius, 1f, 14f, _markerStrip.Center(frame));

            if (objective.Timer > 0f)
                DrawArc(objective.Position, objective.Radius - 30f, objective.Timer / Objective.CaptureTime, 14f, white);
        }

        foreach (var admiralty in _admiralties)
            DrawArc(admiralty.Position, 160f, 1f, 30f, _markerStrip.Center(admiralty.Index + 1));
    }


    private void DrawArc(Vector2 center, float radius, float fraction, float width, in UvRect color)
    {
        const int segments = 72;
        var count = (int) MathF.Ceiling(segments * Math.Clamp(fraction, 0f, 1f));
        var from = center + new Vector2(0f, -radius);
        for (var i = 1; i <= count; i++)
        {
            var angle = i * MathF.Tau / segments;
            var to = center + new Vector2(MathF.Sin(angle), -MathF.Cos(angle)) * radius;
            _markers.AddSegment(from, to, width, color);
            from = to;
        }
    }


    public void Dispose()
    {
        _host.Unpresent();
        _resources.Dispose();
        World.Dispose();
    }
}
