// SPDX-License-Identifier: MIT

using System.Numerics;
using Egodystonic.TinyFFR;
using Egodystonic.TinyFFR.Rendering;
using Egodystonic.TinyFFR.World;

namespace fennecs.demos.tinyffr.Engine;

/// <summary>
///     Anti-aliasing for the flat (2D) scenes. TinyFFR's own anti-aliasing is a post-process, and those
///     scenes are rendered without post-processing, so they are drawn into a buffer at a multiple of the
///     window's resolution instead, and a second scene shows that buffer scaled down to the window.
/// </summary>
internal sealed class Supersampler : IDisposable
{
    public static readonly RenderQualityConfig Flat = new() { PostProcessingEnabled = false };

    private readonly ResourceStack _resources = new();

    /// <summary>Draws the scene into the buffer. Render it before <see cref="Output" />.</summary>
    public Renderer Source { get; }

    /// <summary>Draws the buffer into the window.</summary>
    public Renderer Output { get; }


    public Supersampler(DemoHost host, Scene scene, Camera camera, int factor)
    {
        var factory = host.Factory;
        var size = host.Window.Size;

        var buffer = _resources.Track(factory.RendererBuilder.CreateRenderOutputBuffer((size.X * factor, size.Y * factor)));
        // The output renderer already paces the CPU to the GPU; this one must not wait a second time.
        Source = _resources.Track(factory.RendererBuilder.CreateRenderer(scene, camera, buffer, new RendererCreationConfig
        {
            Quality = Flat,
            GpuSynchronizationFrameBufferCount = -1,
        }));

        var picture = _resources.Track(buffer.CreateDynamicTexture());
        var material = _resources.Track(factory.MaterialBuilder.CreateLightingIgnoringMaterial(picture));
        var screen = _resources.Track(factory.SceneBuilder.CreateScene(new ColorVect(0f, 0f, 0f)));

        // One quad that exactly fills the view of a camera that never moves. A buffer's rows run bottom
        // to top, hence the flipped texture coordinates.
        var view = _resources.Track(new Camera2D(host, Vector2.Zero, zoom: 1f, minZoom: 1f, maxZoom: 1f));
        var quad = _resources.Track(new QuadBatch(host, screen, material, layer: 0, capacity: 1));
        var height = Camera2D.ReferenceHeight;
        quad.Begin();
        quad.Add(Vector2.Zero, 0f, new Vector2(height * size.X / size.Y, height), new UvRect(0f, 1f, 1f, 0f));
        quad.Commit();

        Output = _resources.Track(factory.RendererBuilder.CreateRenderer(screen, view.Camera, host.Window));
        Output.SetQuality(Flat);
    }


    public void Dispose() => _resources.Dispose();
}
