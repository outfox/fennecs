// SPDX-License-Identifier: MIT

using System.Numerics;
using Egodystonic.TinyFFR;
using Egodystonic.TinyFFR.Assets.Materials;

namespace fennecs.demos.tinyffr.Engine;

/// <summary>Small textures painted in code, so the demos need no art of their own.</summary>
internal static class Textures
{
    /// <summary>Creates an RGBA texture by asking for the color of every pixel (u and v run 0..1).</summary>
    public static Texture Paint(DemoHost host, int width, int height, Func<float, float, ColorVect> pixel)
    {
        var texels = new TexelRgba32[width * height];
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
            texels[y * width + x] = new TexelRgba32(pixel((x + 0.5f) / width, (y + 0.5f) / height));

        return host.Factory.TextureBuilder.CreateTexture<TexelRgba32>(texels, (width, height), TextureDataType.ColorSrgb);
    }


    /// <summary>
    ///     Creates a sprite texture from colors with straight alpha, see <see cref="Blend" />.
    /// </summary>
    public static Texture PaintBlended(DemoHost host, int width, int height, Func<float, float, Vector4> pixel, float glow = 0f)
    {
        var texels = new TexelRgba32[width * height];
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
            texels[y * width + x] = Blend(pixel((x + 0.5f) / width, (y + 0.5f) / height), glow);

        return Sprite(host, texels, width, height);
    }


    /// <summary>
    ///     Creates a texture from blended texels for a scene that is presented flat (see DemoHost.Present).
    ///     Such a scene shows texel values as they are, so these skip the usual decoding from sRGB:
    ///     sprites then look, and blend, the way they do in a 2D engine.
    /// </summary>
    public static Texture Sprite(DemoHost host, ReadOnlySpan<TexelRgba32> texels, int width, int height) =>
        host.Factory.TextureBuilder.CreateTexture(texels, (width, height), TextureDataType.LinearData);


    /// <summary>
    ///     Converts a color with straight alpha into the premultiplied texel that TinyFFR's blending
    ///     materials expect. <paramref name="glow" /> (0..1) is the share of the color that is added to
    ///     the scene instead of covering it: 0 is ordinary alpha blending, 1 is additive blending.
    /// </summary>
    public static TexelRgba32 Blend(Vector4 color, float glow = 0f)
    {
        color = Vector4.Clamp(color, Vector4.Zero, Vector4.One);
        var factor = color.W * 255f;
        return new TexelRgba32(
            (byte) (color.X * factor), (byte) (color.Y * factor), (byte) (color.Z * factor), (byte) (color.W * (1f - glow) * 255f));
    }


    /// <summary>0 at the rim of the unit square's inscribed circle, 1 at its center.</summary>
    public static float Falloff(float u, float v)
    {
        var x = u * 2f - 1f;
        var y = v * 2f - 1f;
        return MathF.Max(0f, 1f - MathF.Sqrt(x * x + y * y));
    }
}
