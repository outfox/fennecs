// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Numerics;
using Egodystonic.TinyFFR;
using Egodystonic.TinyFFR.Assets.Materials;
using Egodystonic.TinyFFR.Environment.Input;
using Egodystonic.TinyFFR.World;
using fennecs.demos.godot.Cubes;
using fennecs.demos.tinyffr.Engine;

namespace fennecs.demos.tinyffr.Cubes;

/// <summary>
///     CubesDemo (TinyFFR version). The simulation (CubeMotion.cs, shared with the Godot demo) is 100%
///     CPU and runs in three interchangeable modes. This class owns the shared state (time, amplitude,
///     entity counts, "sliders") and forwards the per-frame work to the active mode sim.
/// </summary>
public sealed class CubesDemo : IDemo
{
    // Calculation: Internal Speed of the Simulation.
    private const float BaseTimeScale = 0.0003f;

    // The simulation's numbers are tuned for Godot's scene; TinyFFR's lighting works in metres.
    internal const float WorldScale = 0.1f;

    // Config: Size of the simulation space
    private const float MaxAmplitude = 400;
    private const float MinAmplitude = 250;

    private const string InfoCommon =
        "All motion is 100% CPU simulation (no GPU). Rendered output and motion are identical in every mode - only the machinery differs.\n\n";

    private const string InfoKeys =
        "\n\n[1] [2] [3] select the mode\n[Up] [Down] Entities simulated\n[Left] [Right] share of them visible";

    private static readonly string[] ModeInfos =
    [
        InfoCommon + "1) fennecs + ModelInstances\n\nEvery cube is its own TinyFFR ModelInstance, stored as a Component on its Entity, next to its Position and index. A single Stream.For runs the motion math and writes each Entity's world matrix.\n\nThat is one object, and one draw call, per cube: the engine does most of the work in this mode." + InfoKeys,
        InfoCommon + "2) fennecs + vertex buffer\n\nState is stored in Components on the Entities:\n- 1x System.Numerics.Vector3 (as Position)\n- 1x integer (as a simple identifier)\n\nA single-threaded Stream.For runs the motion math, then Stream.Raw hands the raw Positions to one big vertex buffer, drawn in a single call." + InfoKeys,
        InfoCommon + "3) fennecs + vertex buffer + Jobs\n\nState is stored in Components on the Entities:\n- 1x System.Numerics.Vector3 (as Position)\n- 1x integer (as a simple identifier)\n\nA parallel Stream.Job spreads the motion math across all CPU cores, then Stream.Raw hands the raw Positions to one big vertex buffer, drawn in a single call." + InfoKeys,
    ];

    private readonly DemoHost _host;
    private readonly ResourceStack _resources = new();
    private readonly Camera _camera;
    private readonly PointLight _orangeLight;
    private readonly PointLight _blueLight;

    private readonly ICubeSim[] _sims;
    private int _mode = 2; // default: 3) fennecs + vertex buffer + Jobs

    // The UI "sliders" of the Godot demo, driven by the arrow keys here.
    private float _simulatedSlider = 0.5f;
    private float _renderedSlider = 0.6f;

    // The simulated Entity count. (not just the visible ones)
    private int _queryCount;
    private int _visibleCount;

    // Calculation: Smoothed values for the simulation.
    private float _time;
    private float _currentTimeScale = BaseTimeScale;
    private float _currentRenderedFraction;
    private Vector3 _currentAmplitude;
    private float _orbit;


    public CubesDemo(DemoHost host)
    {
        _host = host;
        var factory = host.Factory;

        // Engine: one palette texture colors all cubes of the batch; each cube samples a single texel.
        Span<TexelRgba32> palette = stackalloc TexelRgba32[256];
        for (var i = 0; i < palette.Length; i++)
        {
            var hue = Angle.FromFullCircleFraction(0.05f + 0.6f * i / palette.Length);
            palette[i] = new TexelRgba32(ColorVect.FromHueSaturationLightness(hue, 0.85f, 0.6f));
        }
        var paletteMap = _resources.Track(factory.TextureBuilder.CreateTexture<TexelRgba32>(palette, (256, 1), TextureDataType.ColorSrgb));
        var paletteMaterial = _resources.Track(factory.MaterialBuilder.CreateStandardMaterial(paletteMap));

        var plainMap = _resources.Track(factory.TextureBuilder.CreateColorMap(new ColorVect(0.9f, 0.9f, 0.9f), includeAlpha: false));
        var plainMaterial = _resources.Track(factory.MaterialBuilder.CreateStandardMaterial(plainMap));
        var cubeMesh = _resources.Track(factory.MeshBuilder.CreateCuboid(Cuboid.UnitCube));

        _orangeLight = _resources.Track(factory.LightBuilder.CreatePointLight(
            color: new ColorVect(0.93f, 0.5f, 0f), brightness: 150f, maxIlluminationRadius: 120f, castsShadows: false));
        _blueLight = _resources.Track(factory.LightBuilder.CreatePointLight(
            color: new ColorVect(0.24f, 0.46f, 1f), brightness: 125f, maxIlluminationRadius: 120f, castsShadows: false));

        var scene = _resources.Track(factory.SceneBuilder.CreateScene(new ColorVect(0.02f, 0.02f, 0.035f), 1f));
        scene.Add(_orangeLight);
        scene.Add(_blueLight);

        _camera = _resources.Track(factory.CameraBuilder.CreateCamera(new Location(0f, 0f, -20f), Direction.Forward));

        var batch = _resources.Track(new CubeBatch(host, scene, paletteMaterial, CubeMotion.MaxEntities));

        _sims =
        [
            _resources.Track(new SimFennecsInstances(host, scene, cubeMesh, plainMaterial)),
            _resources.Track(new SimFennecsBuffer(batch, useJobs: false)),
            _resources.Track(new SimFennecsBuffer(batch, useJobs: true)),
        ];

        if (host.Options.TryGetValue("mode", out var mode)) _mode = Math.Clamp(int.Parse(mode) - 1, 0, _sims.Length - 1);
        if (host.Options.TryGetValue("simulated", out var simulated)) _simulatedSlider = float.Parse(simulated, CultureInfo.InvariantCulture);
        if (host.Options.TryGetValue("rendered", out var rendered)) _renderedSlider = float.Parse(rendered, CultureInfo.InvariantCulture);

        _sims[_mode].Activate();
        OnSimulatedSliderChanged();
        OnRenderedSliderChanged();

        host.Present(scene, _camera);
    }


    public string Title => "LOTS OF CUBES (TinyFFR Version)";

    public string Info => ModeInfos[_mode];

    public string Stats => $"{_queryCount:N0} simulated\n{_visibleCount:N0} visible";


    /// <summary>
    ///     Advances the shared simulation state and delegates the frame to the active mode sim.
    /// </summary>
    public void Update(float dt)
    {
        HandleInput();

        // Calculation: Accumulate the total elapsed time by adding the current frame time.
        _time += dt * _currentTimeScale;

        // Calculation: Determine the number of entities that will be displayed (also used to smooth out animation).
        _visibleCount = (int) MathF.Floor(_currentRenderedFraction * _queryCount);

        // Make the cloud of cubes denser if there are more cubes.
        var amplitudePortion = Math.Clamp(1.0f - _queryCount / (float) CubeMotion.MaxEntities, 0f, 1f);
        var goalAmplitude = float.Lerp(MinAmplitude, MaxAmplitude, amplitudePortion) * WorldScale * Vector3.One;
        _currentAmplitude = _currentAmplitude * 0.9f + 0.1f * goalAmplitude;

        // The active mode sim runs the motion math and hands the results to TinyFFR's renderer.
        _sims[_mode].UpdateSim(_time, _currentAmplitude, _visibleCount, dt);

        // Engine: the camera and the two lights slowly circle the cloud, in opposite directions.
        _orbit += dt * 0.1f;
        var radius = 200f * WorldScale;
        _camera.Position = new Location(MathF.Sin(_orbit) * radius, 0f, -MathF.Cos(_orbit) * radius);
        _camera.LookAt(Location.Origin, Direction.Up);

        var light = new Vector3(MathF.Sin(-_orbit * 3f), 0.3f, MathF.Cos(-_orbit * 3f)) * radius;
        _orangeLight.Position = Location.FromVector3(light);
        _blueLight.Position = Location.FromVector3(-light);
    }


    private void HandleInput()
    {
        var input = _host.Input;

        if (input.KeyWasPressedThisIteration(KeyboardOrMouseKey.NumberRow1)) SelectMode(0);
        if (input.KeyWasPressedThisIteration(KeyboardOrMouseKey.NumberRow2)) SelectMode(1);
        if (input.KeyWasPressedThisIteration(KeyboardOrMouseKey.NumberRow3)) SelectMode(2);

        var simulated = _simulatedSlider;
        if (input.KeyWasPressedThisIteration(KeyboardOrMouseKey.ArrowUp)) simulated += 0.05f;
        if (input.KeyWasPressedThisIteration(KeyboardOrMouseKey.ArrowDown)) simulated -= 0.05f;
        simulated = Math.Clamp(simulated, 0f, 1f);
        if (simulated != _simulatedSlider)
        {
            _simulatedSlider = simulated;
            OnSimulatedSliderChanged();
        }

        var rendered = _renderedSlider;
        if (input.KeyWasPressedThisIteration(KeyboardOrMouseKey.ArrowRight)) rendered += 0.05f;
        if (input.KeyWasPressedThisIteration(KeyboardOrMouseKey.ArrowLeft)) rendered -= 0.05f;
        rendered = Math.Clamp(rendered, 0f, 1f);
        if (rendered != _renderedSlider)
        {
            _renderedSlider = rendered;
            OnRenderedSliderChanged();
        }
    }


    private void SelectMode(int mode)
    {
        if (mode == _mode) return;

        _sims[_mode].Deactivate();
        _mode = mode;
        _sims[_mode].Activate();
        OnSimulatedSliderChanged();
    }


    private void OnRenderedSliderChanged()
    {
        // Set the number of entities to render
        _currentRenderedFraction = _renderedSlider;

        // Move cubes faster if there are fewer visible
        _currentTimeScale = BaseTimeScale / MathF.Max(_renderedSlider, 0.3f);
    }


    private void OnSimulatedSliderChanged()
    {
        // Set the number of entities to simulate
        var count = (int) Math.Ceiling(Math.Pow(_simulatedSlider, Math.Sqrt(2)) * CubeMotion.MaxEntities);
        count = Math.Clamp((count + 99) / 100 * 100, 0, _sims[_mode].MaxCount);

        _queryCount = count;
        _sims[_mode].SetSimulatedCount(count);
    }


    public void Dispose()
    {
        _host.Unpresent();
        _resources.Dispose();
    }
}
