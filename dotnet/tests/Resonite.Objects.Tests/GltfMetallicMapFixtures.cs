using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Resonite.Assets.Packages;
using Resonite.Assets.Textures;

namespace Resonite.Objects.Tests;

/// <summary>metallic_roughness_texture with chosen factors and source images, and the maps a package holds.</summary>
internal static partial class GltfMetallicMapFixtures
{
    public const string Fixture = "metallic_roughness_texture";
    private const int Width = 3, Height = 2;

    /// <summary>RGB samples covering both ends and odd values, the same at either depth, scaled to it.</summary>
    public static PixelImage Source(int bitDepth)
    {
        int[] eightBit = [0, 255, 128, 1, 254, 77, 200, 3, 99, 31, 64, 250, 17, 180, 255, 0, 0, 133];
        int max = (1 << bitDepth) - 1;
        var image = new PixelImage(Width, Height, PixelLayout.Rgb, bitDepth);
        for (int index = 0; index < eightBit.Length; index++)
        {
            // An odd low byte at 16 bits, so the source uses the whole depth.
            int value = bitDepth == 8 ? eightBit[index] : Math.Min(max, eightBit[index] * 257 + index % 2);
            if (bitDepth == 8)
                image.Samples[index] = (byte)value;
            else
            {
                image.Samples[index * 2] = (byte)(value >> 8);
                image.Samples[index * 2 + 1] = (byte)value;
            }
        }
        return image;
    }

    public static string Variant(float? metallicFactor, float? roughnessFactor, PixelImage? source) =>
        GltfFixtures.Variant(Fixture, file =>
        {
            var pbr = file["materials"]![0]!["pbrMetallicRoughness"]!.AsObject();
            Set(pbr, "metallicFactor", metallicFactor);
            Set(pbr, "roughnessFactor", roughnessFactor);
            if (source is not null)
                file["images"]![0] = new JsonObject { ["uri"] = "data:image/png;base64," + Convert.ToBase64String(PngFormat.Write(source)) };
        });

    /// <summary>The map a texture id names in the package, read back from its PNG bytes.</summary>
    public static PixelImage Map(string text, string package, string textureId)
    {
        Match line = Regex.Match(text, $"StaticTexture2D as {Regex.Escape(textureId)} {{ URL = \"([^\"]+)\"");
        Assert.True(line.Success, $"no texture {textureId} in:\n{text}");
        using var opened = ResonitePackage.Open(package);
        return PngFormat.Read(opened.ReadAsset(PackageLayout.SignatureFromUrl(line.Groups[1].Value)!)).Pixels;
    }

    /// <summary>The float repack an exact reader gives: metallic in RGB, 1 - roughness in alpha.</summary>
    public static float[] Repacked(PixelImage source, float metallicFactor, float roughnessFactor)
    {
        float scale = 1f / source.MaxSample;
        var texels = new float[Width * Height * 4];
        for (int texel = 0; texel < Width * Height; texel++)
        {
            float metallic = source.Sample(texel % Width, texel / Width, 2) * scale * metallicFactor;
            float roughness = source.Sample(texel % Width, texel / Width, 1) * scale * roughnessFactor;
            texels[texel * 4] = texels[texel * 4 + 1] = texels[texel * 4 + 2] = metallic;
            texels[texel * 4 + 3] = 1f - roughness;
        }
        return texels;
    }

    public static int RoundedAt(float value, int max) => (int)Math.Round((double)value * max, MidpointRounding.AwayFromZero);

    public static string Exact(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static void Set(JsonObject pbr, string name, float? value)
    {
        if (value is { } given)
            pbr[name] = given;
        else
            pbr.Remove(name);
    }
}
