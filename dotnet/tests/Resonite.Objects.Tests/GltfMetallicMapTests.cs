using System.Text.RegularExpressions;
using Resonite.Assets.Textures;
using Resonite.Code.Catalogs;
using Resonite.Objects.Import.Gltf;
using static Resonite.Objects.Tests.GltfMetallicMapFixtures;
using static Resonite.Objects.Tests.SaveTestSupport;

namespace Resonite.Objects.Tests;

/// <summary>A metallic-roughness texture repacked into PBS_Metallic's map, at the depth its factors need.</summary>
public class GltfMetallicMapTests
{
    private const string MapId = "texture_0_metallic";

    private static Catalog GltfCatalog { get; } = Resonite.Code.Catalogs.Catalog.Load(GltfFixtures.Catalog);

    [Theory]
    [InlineData(8)]
    [InlineData(16)]
    public void Factors_at_one_give_a_map_at_the_source_depth_with_exact_samples(int bitDepth)
    {
        PixelImage source = Source(bitDepth);
        var (result, map) = Written(Variant(null, null, source));
        Assert.Equal(bitDepth, map.BitDepth);
        Assert.Equal(PixelLayout.Rgba, map.Layout);
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
            {
                int metallic = source.Sample(x, y, 2), roughness = source.Sample(x, y, 1);
                Assert.Equal([metallic, metallic, metallic, source.MaxSample - roughness], Enumerable.Range(0, 4).Select(channel => map.Sample(x, y, channel)));
            }
        Assert.DoesNotContain(result.Warnings, warning => warning.StartsWith(GltfReportFindings.MetallicMapRounded, StringComparison.Ordinal));
    }

    [Fact]
    public void A_factor_on_an_eight_bit_source_gives_a_sixteen_bit_map_of_the_rounded_float_repack()
    {
        PixelImage source = Source(8);
        var (result, map) = Written(Variant(0.5f, 0.3f, source));
        Assert.Equal(16, map.BitDepth);
        float[] repacked = Repacked(source, 0.5f, 0.3f);
        Assert.Equal(repacked.Select(value => RoundedAt(value, map.MaxSample)), Samples(map));
        Assert.DoesNotContain(result.Warnings, warning => warning.StartsWith(GltfReportFindings.MetallicMapRounded, StringComparison.Ordinal));
    }

    [Fact]
    public void A_factor_on_a_sixteen_bit_source_is_a_finding_with_its_worst_error()
    {
        PixelImage source = Source(16);
        var (result, map) = Written(Variant(0.5f, 0.3f, source));
        Assert.Equal(16, map.BitDepth);
        float[] repacked = Repacked(source, 0.5f, 0.3f);
        int[] stored = Samples(map);
        Assert.Equal(repacked.Select(value => RoundedAt(value, map.MaxSample)), stored);
        double worst = repacked.Select((value, index) => Math.Abs(stored[index] / 65535.0 - value)).Max();
        Assert.True(worst > 0, "the fixture must round, or the finding's error cannot be checked");
        string finding = Assert.Single(result.Warnings, warning => warning.StartsWith(GltfReportFindings.MetallicMapRounded, StringComparison.Ordinal));
        Assert.Contains($"worst error {Exact(worst)} (", finding, StringComparison.Ordinal);
    }

    [Fact]
    public void Only_the_roughness_factor_off_one_still_writes_sixteen_bits()
    {
        var (_, map) = Written(Variant(1f, 0.5f, Source(8)));
        Assert.Equal(16, map.BitDepth);
    }

    [Fact]
    public void The_material_samples_the_map_and_the_source_image_is_kept_as_the_file_has_it()
    {
        var (result, _) = Written(Variant(null, null, Source(8)));
        Assert.Contains($"MetallicMap = @{MapId}", result.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Metallic = ", result.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Smoothness = ", result.Text, StringComparison.Ordinal);
        Assert.Contains("StaticTexture2D as image_0 { URL = ", result.Text, StringComparison.Ordinal);
        Assert.Contains("(kept as the file has it, a repacked copy is sampled)", result.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Factors_left_at_the_engine_default_are_not_baked_into_the_map()
    {
        PixelImage source = Source(8);
        string variant = Variant(0.5f, 0.3f, source);
        var (result, package) = GltfFixtures.WriteFile(variant, GltfCatalog, Profile, GltfFindings.MetallicRoughnessFactors);
        PixelImage map = Map(result.Text, package, MapId);
        Assert.Equal(8, map.BitDepth);
        Assert.Equal(source.MaxSample - source.Sample(1, 0, 1), map.Sample(1, 0, 3));
    }

    [Theory]
    [InlineData(false, false, "PBS_Metallic")]
    [InlineData(true, false, "PBS_DualSidedMetallic")]
    [InlineData(false, true, "PBS_MultiUV_Metallic")]
    public void The_map_is_marked_linear_under_every_material_type(bool doubleSided, bool secondUvSet, string type)
    {
        string variant = GltfFixtures.Variant(Fixture, file =>
        {
            var material = file["materials"]![0]!.AsObject();
            material["doubleSided"] = doubleSided;
            if (secondUvSet)
                material["pbrMetallicRoughness"]!["metallicRoughnessTexture"]!["texCoord"] = 1;
        });
        var (result, _) = GltfFixtures.WriteFile(variant, GltfCatalog, Profile);
        Assert.Contains($"{type} as ", result.Text, StringComparison.Ordinal);
        Assert.Matches($"StaticTexture2D as {MapId} {{ URL = \"[^\"]+\"; PreferredProfile = Linear[; ]", result.Text);
    }

    [Fact]
    public void One_texture_under_two_material_types_shares_one_linear_map()
    {
        string variant = GltfFixtures.Variant(Fixture, file =>
        {
            var second = file["materials"]![0]!.DeepClone().AsObject();
            second["doubleSided"] = true;
            file["materials"]!.AsArray().Add(second);
            var primitive = file["meshes"]![0]!["primitives"]![0]!.DeepClone().AsObject();
            primitive["material"] = 1;
            file["meshes"]![0]!["primitives"]!.AsArray().Add(primitive);
        });
        var (result, _) = GltfFixtures.WriteFile(variant, GltfCatalog, Profile);
        Assert.Matches($"StaticTexture2D as {MapId} {{ URL = \"[^\"]+\"; PreferredProfile = Linear[; ]", result.Text);
        Assert.DoesNotContain($"{MapId}_1", result.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("PreferredProfile = sRGB", result.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "PBS_Metallic", "0.735357")]
    [InlineData(true, "PBS_DualSidedMetallic", "0.5")]
    public void A_metallic_factor_without_a_map_is_written_so_the_shader_reads_it(bool doubleSided, string type, string written)
    {
        string variant = GltfFixtures.Variant(Fixture, file =>
        {
            var material = file["materials"]![0]!.AsObject();
            material["doubleSided"] = doubleSided;
            var pbr = material["pbrMetallicRoughness"]!.AsObject();
            pbr.Remove("metallicRoughnessTexture");
            pbr["metallicFactor"] = 0.5;
        });
        var (result, _) = GltfFixtures.WriteFile(variant, GltfCatalog, Profile);
        Assert.Equal($"{type} {written}", Regex.Match(result.Text, @"(PBS_\w+) as material_0 \{[^}]*Metallic = ([0-9.]+)").Result("$1 $2"));
    }

    [Fact]
    public void A_texture_left_at_the_engine_default_has_no_map()
    {
        var (result, _) = GltfFixtures.Write(Fixture, GltfCatalog, Profile, GltfFindings.MetallicRoughnessTexture);
        Assert.DoesNotContain("MetallicMap", result.Text, StringComparison.Ordinal);
        Assert.Contains("(no material samples it)", result.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_texture_left_at_the_engine_default_writes_no_factors_so_the_material_keeps_its_defaults()
    {
        string variant = GltfFixtures.Variant(Fixture, file =>
        {
            var pbr = file["materials"]![0]!["pbrMetallicRoughness"]!.AsObject();
            pbr["metallicFactor"] = 0.4;
            pbr["roughnessFactor"] = 0.3;
        });
        var (result, _) = GltfFixtures.WriteFile(variant, GltfCatalog, Profile, GltfFindings.MetallicRoughnessTexture);
        string material = Regex.Match(result.Text, @"PBS_Metallic as material_0 \{[^}]*\}").Value;
        Assert.NotEmpty(material);
        Assert.DoesNotContain("Metallic = ", material, StringComparison.Ordinal);
        Assert.DoesNotContain("Smoothness = ", material, StringComparison.Ordinal);
    }

    [Fact]
    public void Two_materials_with_different_factors_get_a_map_each()
    {
        string variant = GltfFixtures.Variant(Fixture, file =>
        {
            var second = file["materials"]![0]!.DeepClone().AsObject();
            second["pbrMetallicRoughness"]!["metallicFactor"] = 1;
            second["pbrMetallicRoughness"]!["roughnessFactor"] = 1;
            file["materials"]!.AsArray().Add(second);
            var primitive = file["meshes"]![0]!["primitives"]![0]!.DeepClone().AsObject();
            primitive["material"] = 1;
            file["meshes"]![0]!["primitives"]!.AsArray().Add(primitive);
        });
        var (result, package) = GltfFixtures.WriteFile(variant, GltfCatalog, Profile);
        Assert.Equal(16, Map(result.Text, package, MapId).BitDepth);
        Assert.Equal(8, Map(result.Text, package, MapId + "_1").BitDepth);
    }

    [Fact]
    public void An_image_the_repack_cannot_read_is_refused_with_the_finding_that_accepts_it()
    {
        byte[] webp = [.. "RIFF"u8.ToArray(), 0, 0, 0, 0, .. "WEBPVP8 "u8.ToArray()];
        string variant = GltfFixtures.Variant(Fixture, file => file["images"]![0] = new System.Text.Json.Nodes.JsonObject { ["uri"] = "data:image/webp;base64," + Convert.ToBase64String(webp) });
        var refused = Assert.Throws<GltfPackageException>(() => GltfFixtures.WriteFile(variant, GltfCatalog, Profile));
        string reason = Assert.Single(refused.Reasons);
        Assert.Contains("its metallic map cannot be repacked: The file is WebP", reason, StringComparison.Ordinal);
        Assert.Contains(GltfFindings.MetallicRoughnessTexture, reason, StringComparison.Ordinal);
    }

    private static (GltfPackageResult Result, PixelImage Map) Written(string variant)
    {
        var (result, package) = GltfFixtures.WriteFile(variant, GltfCatalog, Profile);
        return (result, Map(result.Text, package, MapId));
    }

    private static int[] Samples(PixelImage map) =>
        [.. Enumerable.Range(0, map.Width * map.Height * 4).Select(index => map.Sample(index / 4 % map.Width, index / 4 / map.Width, index % 4))];
}
