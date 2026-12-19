// SPDX-License-Identifier: MIT

using System.Numerics;
using Egodystonic.TinyFFR.Assets.Materials;

namespace fennecs.demos.tinyffr.Engine;

/// <summary>A texture that is a horizontal strip of equally sized frames, and the material that draws it.</summary>
internal readonly record struct SpriteStrip(Material Material, Vector2 FrameSize, int Frames)
{
    /// <summary>The frame for a progress of 0..1 through the strip.</summary>
    public UvRect At(float progress) => UvRect.Frame(Math.Clamp((int) (progress * Frames), 0, Frames - 1), Frames);

    /// <summary>The single texel in the middle of a frame, for strips of flat colors.</summary>
    public UvRect Center(int frame) => UvRect.Point((frame + 0.5f) / Frames, 0.5f);
}


/// <summary>
///     Loads sprites and bakes into them what Godot does at draw time with modulate and shaders: each
///     tint, fade or animation step becomes a frame of a strip, picked through texture coordinates.
///     The blend mode is baked in the same way, see <see cref="Textures.Blend" />.
/// </summary>
internal static class Sprites
{
    /// <summary>
    ///     Loads an image that is a strip of <paramref name="frames" /> animation frames.
    ///     <paramref name="shade" /> may recolor each frame, given its progress (0..1) through the strip.
    /// </summary>
    public static SpriteStrip LoadStrip(
        DemoHost host, ResourceStack resources, string file, int frames, Func<float, Vector4, Vector4>? shade = null, float glow = 0f) =>
        Load(host, resources, file, frames, 1, shade, glow);


    /// <summary>
    ///     Loads a single image and repeats it as <paramref name="variants" /> frames, each recolored by
    ///     <paramref name="shade" />, given the frame's progress (0..1) through the strip.
    /// </summary>
    public static SpriteStrip LoadVariants(
        DemoHost host, ResourceStack resources, string file, int variants, Func<float, Vector4, Vector4> shade) =>
        Load(host, resources, file, 1, variants, shade, 0f);


    private static SpriteStrip Load(
        DemoHost host, ResourceStack resources, string file, int frames, int copies, Func<float, Vector4, Vector4>? shade, float glow)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", file);
        var loader = host.Factory.AssetLoader;

        var (width, height) = loader.ReadTextureMetadata(path).Dimensions;
        var source = new TexelRgba32[width * height];
        loader.ReadTexture<TexelRgba32>(path, source);

        var totalFrames = frames * copies;
        var outWidth = width * copies;
        var frameWidth = outWidth / totalFrames;
        var target = new TexelRgba32[outWidth * height];

        for (var y = 0; y < height; y++)
        for (var x = 0; x < outWidth; x++)
        {
            var texel = source[y * width + x % width];
            var color = new Vector4(texel.R, texel.G, texel.B, texel.A) / 255f;
            if (shade != null) color = shade((float) (x / frameWidth) / totalFrames, color);
            target[y * outWidth + x] = Textures.Blend(color, glow);
        }

        var texture = resources.Track(Textures.Sprite(host, target, outWidth, height));
        var material = resources.Track(host.Factory.MaterialBuilder.CreateLightingIgnoringMaterial(texture));
        return new SpriteStrip(material, new Vector2(frameWidth, height), totalFrames);
    }


    /// <summary>
    ///     Paints a strip in code: <paramref name="pixel" /> gets the frame's progress and the position (0..1) in it.
    /// </summary>
    public static SpriteStrip PaintStrip(
        DemoHost host, ResourceStack resources, int frameWidth, int frameHeight, int frames, Func<float, float, float, Vector4> pixel,
        float glow = 0f)
    {
        var texture = resources.Track(Textures.PaintBlended(host, frameWidth * frames, frameHeight, (u, v) =>
        {
            var frame = Math.Min((int) (u * frames), frames - 1);
            return pixel((float) frame / frames, u * frames - frame, v);
        }, glow));
        var material = resources.Track(host.Factory.MaterialBuilder.CreateLightingIgnoringMaterial(texture));
        return new SpriteStrip(material, new Vector2(frameWidth, frameHeight), frames);
    }
}
