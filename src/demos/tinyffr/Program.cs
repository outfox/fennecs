// SPDX-License-Identifier: MIT

using System.Diagnostics;
using Egodystonic.TinyFFR.Environment.Input;
using fennecs.demos.tinyffr.Battleships;
using fennecs.demos.tinyffr.Cubes;
using fennecs.demos.tinyffr.Engine;
using fennecs.demos.tinyffr.NBody;

// Usage: fennecs.demos.tinyffr [cubes|nbody|battleships] [--vsync] [--set name=value]...
// The arguments for unattended runs (--frames, --screenshot, --dt, --cycle) are explained in README.md.

var start = "cubes";
var vsync = false;
var frames = int.MaxValue;
var cycle = 0;
float? fixedDt = null;
string? screenshot = null;
var options = new Dictionary<string, string>();

for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--vsync": vsync = true; break;
        case "--no-vsync": vsync = false; break;
        case "--frames": frames = int.Parse(args[++i]); break;
        case "--cycle": cycle = int.Parse(args[++i]); break;
        case "--dt": fixedDt = float.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); break;
        case "--screenshot": screenshot = Path.GetFullPath(args[++i]); break;
        case "--set":
            var pair = args[++i].Split('=', 2);
            options[pair[0]] = pair[1];
            break;
        default: start = args[i].ToLowerInvariant(); break;
    }
}

using var host = new DemoHost(vsync, options);

(string Name, KeyboardOrMouseKey Key, Func<DemoHost, IDemo> Create)[] demos =
[
    ("cubes", KeyboardOrMouseKey.F1, static h => new CubesDemo(h)),
    ("nbody", KeyboardOrMouseKey.F2, static h => new NBodyDemo(h)),
    ("battleships", KeyboardOrMouseKey.F3, static h => new BattleShipsDemo(h)),
];

var current = Math.Max(0, Array.FindIndex(demos, d => d.Name == start));
var demo = demos[current].Create(host);

// Frames that are left out of the measurements, while Entities spawn and buffers fill.
const int Warmup = 120;

var frame = 0;
var slowest = 0.0;
var measuredFrom = 0.0;
var clock = Stopwatch.StartNew();

while (!host.Loop.Input.UserQuitRequested && frame < frames)
{
    var dt = MathF.Min((float) host.Loop.IterateOnce().TotalSeconds, 0.1f);
    if (fixedDt.HasValue) dt = fixedDt.Value;

    var input = host.Input;
    if (input.KeyWasPressedThisIteration(KeyboardOrMouseKey.Escape)) break;

    var next = cycle > 0 && frame > 0 && frame % cycle == 0 ? (current + 1) % demos.Length : current;
    for (var i = 0; i < demos.Length; i++)
        if (input.KeyWasPressedThisIteration(demos[i].Key)) next = i;

    if (next != current)
    {
        demo.Dispose();
        current = next;
        demo = demos[current].Create(host);
    }

    var before = clock.Elapsed.TotalMilliseconds;
    demo.Update(dt);
    host.Render(demo, dt);
    if (frame > Warmup) slowest = Math.Max(slowest, clock.Elapsed.TotalMilliseconds - before);

    frame++;
    if (frame == Warmup) measuredFrom = clock.Elapsed.TotalSeconds;
}

if (frames != int.MaxValue)
{
    var fps = (frame - Warmup) / (clock.Elapsed.TotalSeconds - measuredFrom);
    Console.WriteLine($"{demos[current].Name}: {frame} frames, {fps:F0} fps average, slowest frame {slowest:F1} ms");
    Console.WriteLine(demo.Stats.Replace('\n', ' '));
}

if (screenshot != null) host.CaptureScreenshot(screenshot);

demo.Dispose();
