using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Resonite.Assets.Packages;
using Resonite.Assets.Textures;
using Resonite.Code.Catalogs;
using Resonite.Objects.Import.Gltf;
using static Resonite.Objects.Tests.GltfMetallicMapFixtures;
using static Resonite.Objects.Tests.SaveTestSupport;

namespace Resonite.Objects.Tests;

/// <summary>An occlusion texture, with glTF's red in the channel the material type reads.</summary>
public class GltfOcclusionMapTests
{
    private const string Fixture = "occlusion_texture";

    private static Catalog GltfCatalog { get; } = Resonite.Code.Catalogs.Catalog.Load(GltfFixtures.Catalog);

    private static (string Text, string Package) Write(PixelImage source, bool doubleSided)
    {
        string variant = GltfFixtures.Variant(Fixture, file =>
        {
            file["images"]![0] = new JsonObject { ["uri"] = "data:image/png;base64," + Convert.ToBase64String(PngFormat.Write(source)) };
            file["materials"]![0]!["doubleSided"] = doubleSided;
        });
        var (result, package) = GltfFixtures.WriteFile(variant, GltfCatalog, Profile);
        return (result.Text, package);
    }

    private static string OcclusionId(string text) => Regex.Match(text, @"OcclusionMap = @(\w+)").Groups[1].Value;

    [Theory]
    [InlineData(8)]
    [InlineData(16)]
    public void PBS_Metallic_gets_the_red_channel_in_green_at_the_source_depth(int bitDepth)
    {
        PixelImage source = Source(bitDepth);
        var (text, package) = Write(source, doubleSided: false);
        Assert.Contains("PBS_Metallic as ", text, StringComparison.Ordinal);
        string id = OcclusionId(text);
        Assert.EndsWith("_green", id, StringComparison.Ordinal);
        PixelImage map = Map(text, package, id);
        Assert.Equal(bitDepth, map.BitDepth);
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
                Assert.Equal([source.Sample(x, y, 0), source.Sample(x, y, 0), source.Sample(x, y, 2), source.MaxSample],
                    Enumerable.Range(0, 4).Select(channel => map.Sample(x, y, channel)));
        Assert.Matches($"StaticTexture2D as {id} {{ URL = \"[^\"]+\"; PreferredProfile = Linear[; ]", text);
    }

    [Fact]
    public void The_source_image_stays_in_the_package_as_the_file_has_it()
    {
        PixelImage source = Source(8);
        var (text, package) = Write(source, doubleSided: false);
        Assert.Contains("(kept as the file has it, a repacked copy is sampled)", text, StringComparison.Ordinal);
        Assert.True(source.SameSamples(Map(text, package, "image_0")));
    }

    [Fact]
    public void A_type_that_reads_red_keeps_the_image_as_it_is()
    {
        PixelImage source = Source(8);
        var (text, package) = Write(source, doubleSided: true);
        Assert.Contains("PBS_DualSidedMetallic as ", text, StringComparison.Ordinal);
        string id = OcclusionId(text);
        Assert.DoesNotContain("_green", id, StringComparison.Ordinal);
        Assert.True(source.SameSamples(Map(text, package, id)));
    }
}
