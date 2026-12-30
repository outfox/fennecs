# fennecs TinyFFR Demos

The three [Godot demos](../godot) for **fenn**ecs, ported to [TinyFFR](https://tinyffr.dev/), a small C# rendering
library that comes as a single NuGet package (`Egodystonic.TinyFFR`). There is no editor and no scene file: the whole
thing is one console project.

| Key    | Demo                                                                                              |
|--------|---------------------------------------------------------------------------------------------------|
| **F1** | Lots of Cubes: CPU simulation of up to 100,000 Entities, in three interchangeable modes           |
| **F2** | N-Body Problem: Entity-Entity relations; cliques of stars attracting each other                   |
| **F3** | Battleships: ships, turrets, shells and effects as Entities, with a spatial index built per frame |

## Running

From this directory, with the .NET 10 SDK:

```nu
dotnet run -c Release
dotnet run -c Release -- battleships
dotnet run -c Release -- cubes --vsync --set mode=2
```

Controls are listed in each demo's text. In short: **1 2 3** and the arrow keys in Cubes; mouse wheel to zoom and
right or middle button to pan in the two 2D demos; **Esc** quits.

For unattended runs (benchmarks, screenshots):

| Argument               | Effect                                                                    |
|------------------------|---------------------------------------------------------------------------|
| `--vsync`              | Wait for the display; without it, frames render as fast as possible       |
| `--frames N`           | Exit after N frames and print the average frame rate                      |
| `--screenshot file`    | Save the last frame (the text overlay goes to a second file next to it)   |
| `--dt seconds`         | Advance the simulation by a fixed step per frame, to fast-forward         |
| `--cycle N`            | Switch to the next demo every N frames                                    |
| `--set name=value`     | Demo options: `mode`, `simulated`, `rendered` (Cubes); `zoom`, `center` (Battleships) |
| `--set aa=none`        | Anti-aliasing: `none`, `fxaa` or `taa` (default); see below               |
| `--set supersampling=N`| Resolution multiple the 2D demos are rendered at, 1 to 4 (default 2)      |

## What is shared with the Godot demos, and what is not

The ECS side is the same. The Cubes motion math (`CubeMotion.cs`) and the N-Body Components (`Components.cs`) are
compiled straight from the Godot project's folders, and the Battleships systems are the Godot ones with the node
types swapped for plain classes.

The rendering side had to be built differently, because TinyFFR has no instanced drawing (no MultiMesh) and no custom
shaders. `Engine/` holds what replaces them:

- `CubeBatch` and `QuadBatch` expand Entities into the vertices of one dynamic vertex buffer per batch, on the CPU,
  every frame. A batch is one draw call.
- Per-instance color comes from texture coordinates: each cube or quad points at one texel of a palette, or at one
  frame of a sprite strip. `Sprites` bakes what Godot does with `modulate` and with shaders (faction colors, fading,
  animation frames, additive blending) into those strips when they are loaded.
- `Camera2D` and `DemoHost.Present(flat: true)` turn the 3D renderer into a 2D one: an orthographic camera looking at
  a plane, draw order instead of depth, and post-processing switched off so that sprites keep their colors.
- The text is a TinyFFR canvas scene, composited over the demo's scene.
- Anti-aliasing: TinyFFR's own modes (FXAA and TAA) are post-processes, so they only apply to the Cubes demo. The 2D
  demos are supersampled instead: `Supersampler` renders them into a buffer at twice the window's resolution, and a
  second scene shows that buffer scaled down.

Mode 1 of the Cubes demo does it the plain way instead, with one TinyFFR `ModelInstance` per Entity, stored as a
Component.

## Measurements

Ryzen 9 5900X, RTX 3080, Windows 11, 1600×900, Release build, vsync off. Frame rates are averages over the run
after a warm-up of 120 frames. The Cubes table was measured with `--set aa=fxaa`.

| Cubes                         | Default (37,600 simulated, 22,560 visible) | 100,000 simulated and visible |
|-------------------------------|-------------------------------------------:|------------------------------:|
| 1) ModelInstance per cube     |                                     72 fps |                        25 fps |
| 2) vertex buffer, `For`       |                                    145 fps |                        42 fps |
| 3) vertex buffer, `Job`       |                                    251 fps |                        64 fps |

Mode 1 scales almost linearly with the number of instances, hidden or not: 10,000 run at 294 fps, 20,000 at 142 fps
and 50,000 at 56 fps.

FXAA costs next to nothing. TAA, the default, ran about a fifth slower in mode 3 at the default counts: 176 to 189 fps
against 228.

N-Body (about 300 Entities) and Battleships (about 170 ships with 1,700 turrets, plus shells and effects) both run
at around 180 fps with the default 2× supersampling, and at 500 to 650 fps without it (`--set aa=none`). The extra
render pass alone accounts for part of that: at 1× (`--set supersampling=1`) N-Body runs at about 300 fps.

In the vertex buffer modes, the frame is spent filling the buffer: a cube is 24 vertices of 36 bytes, so 100,000 cubes
are 86 MB written and uploaded per frame. Godot's MultiMesh needs one transform per cube for the same picture.

## Licenses

- TinyFFR is not open source in the usual sense. At the time of writing, version 1.2.0 is published under
  "FSL-1.1-MIT (Modified)", which restricts competing uses and converts to MIT after two years. Check its terms before
  building on it.
- The Battleships sprites are read from `../godot/Battleships/Sprites` at build time. They are by csaba felvegi
  (chabull) and licensed CC-BY-SA 3.0; see `LICENSE.TXT.txt` in that folder, which is copied next to them in the build
  output.
