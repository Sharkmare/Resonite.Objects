#if ENGINE
using Elements.Core;
using FrooxEngine;
using Renderite.Shared;
using Resonite.Code.Catalogs;
using Resonite.Objects.Import.Gltf;
using Resonite.Objects.Tests;
using static Resonite.Objects.Tests.SaveTestSupport;

namespace Resonite.Objects.EngineTests;

/// <summary>Each finding a glTF package avoids, proven by the engine holding the author's value.</summary>
[Collection(OfflineEngineCollection.Name)]
public class GltfPackageEngineTests(OfflineEngineFixture fixture)
{
    private const int SettleFrames = 3;
    private readonly OfflineEngine _engine = fixture.Engine;

    private static Catalog GltfCatalog { get; } = Resonite.Code.Catalogs.Catalog.Load(GltfFixtures.Catalog);

    [Fact]
    public void Morph_target_weights_reach_the_renderer() => Twice(GltfFindings.MorphTargetWeights, "morph_target_weights",
        root => root.GetComponentInChildren<SkinnedMeshRenderer>().BlendShapeWeights.Select(weight => weight).ToArray(),
        file => GltfFixtures.Floats(file["meshes"]![0]!["weights"]!),
        engineDefault: _ => Array.Empty<float>());

    [Fact]
    public void Metallic_and_roughness_factors_reach_the_material() => Twice(GltfFindings.MetallicRoughnessFactors, "default_pbr_factors",
        root => { var material = root.GetComponentInChildren<PBS_Metallic>(); return (material.Metallic.Value, material.Smoothness.Value); },
        // the fixture leaves both factors out, so glTF's defaults apply: metallic 1, roughness 1
        file => (1f, 1f - 1f),
        engineDefault: _ => { var fresh = GltfEngineReads.New<PBS_Metallic>(_engine); return (fresh.Metallic.Value, fresh.Smoothness.Value); });

    [Fact]
    public void An_occlusion_texture_reaches_the_material() => Twice(GltfFindings.OcclusionTexture, "occlusion_texture",
        // PBS_Metallic samples a repacked copy, so its URL is not the image's.
        root => root.GetComponentInChildren<PBS_Metallic>().OcclusionMap.Target is StaticTexture2D texture ? texture.URL.Value?.ToString() is { } url && url != GltfFixtures.ImageUrl("occlusion_texture", 0) : null as bool?,
        _ => true,
        engineDefault: _ => (bool?)null);

    [Fact]
    public void Alpha_modes_reach_the_materials() => Twice(GltfFindings.AlphaMode, "alpha_modes",
        root => GltfEngineReads.MaterialsInOrder(root).Cast<PBS_Metallic>().Select(material => (material.BlendMode.Value, material.AlphaCutoff.Value)).ToArray(),
        file => file["materials"]!.AsArray().Select(material => (
            (string?)material!["alphaMode"] switch { "BLEND" => BlendMode.Alpha, "MASK" => BlendMode.Cutout, _ => BlendMode.Opaque },
            (string?)material["alphaMode"] == "MASK" ? (float)material["alphaCutoff"]! : GltfEngineReads.New<PBS_Metallic>(_engine).AlphaCutoff.Value)).ToArray(),
        engineDefault: file => file["materials"]!.AsArray().Select(_ => (GltfEngineReads.New<PBS_Metallic>(_engine).BlendMode.Value, GltfEngineReads.New<PBS_Metallic>(_engine).AlphaCutoff.Value)).ToArray());

    [Fact]
    public void A_double_sided_material_is_dual_sided() => Twice(GltfFindings.DoubleSided, "double_sided",
        root => GltfEngineReads.MaterialsInOrder(root).Single() is PBS_DualSidedMetallic dual ? $"{nameof(PBS_DualSidedMetallic)} {dual.Culling.Value}" : GltfEngineReads.MaterialsInOrder(root).Single().GetType().Name,
        file => $"{nameof(PBS_DualSidedMetallic)} {Culling.Off}",
        engineDefault: _ => nameof(PBS_Metallic));

    [Fact]
    public void An_unlit_material_is_unlit() => Twice(GltfFindings.Unlit, "unlit",
        root => GltfEngineReads.MaterialsInOrder(root).Single().GetType().Name,
        file => nameof(UnlitMaterial),
        engineDefault: _ => nameof(PBS_Metallic));

    [Fact]
    public void The_normal_scale_reaches_the_material() => Twice(GltfFindings.NormalScale, "normal_scale",
        root => root.GetComponentInChildren<PBS_Metallic>().NormalScale.Value,
        file => (float)file["materials"]![0]!["normalTexture"]!["scale"]!,
        engineDefault: _ => GltfEngineReads.New<PBS_Metallic>(_engine).NormalScale.Value);

    [Fact]
    public void A_second_uv_set_is_sampled() => Twice(GltfFindings.TextureUvSet, "second_uv_set",
        root => GltfEngineReads.MaterialsInOrder(root).Single() is PBS_MultiUV_Metallic multi ? multi.AlbedoUV.Value : -1,
        file => (int)file["materials"]![0]!["pbrMetallicRoughness"]!["baseColorTexture"]!["texCoord"]!,
        engineDefault: _ => -1);

    [Fact]
    public void The_emissive_strength_reaches_the_material() => Twice(GltfFindings.EmissiveStrength, "emissive_strength",
        root => root.GetComponentInChildren<PBS_Metallic>().EmissiveColor.Value,
        file => GltfEngineReads.Emissive(file, strength: (float)file["materials"]![0]!["extensions"]!["KHR_materials_emissive_strength"]!["emissiveStrength"]!),
        engineDefault: file => GltfEngineReads.Emissive(file, strength: 1));

    [Fact]
    public void The_sampler_wrap_modes_reach_the_texture() => Twice(GltfFindings.SamplerWrapMode, "sampler_wrap_mode",
        root => { var texture = root.GetComponentInChildren<StaticTexture2D>(); return (texture.WrapModeU.Value, texture.WrapModeV.Value); },
        file => (GltfEngineReads.Wrap((int)file["samplers"]![0]!["wrapS"]!), GltfEngineReads.Wrap((int)file["samplers"]![0]!["wrapT"]!)),
        engineDefault: _ => { var fresh = GltfEngineReads.New<StaticTexture2D>(_engine); return (fresh.WrapModeU.Value, fresh.WrapModeV.Value); });

    [Fact]
    public void The_sampler_filter_reaches_the_texture() => Twice(GltfFindings.SamplerFilter, "sampler_filter",
        root => { var texture = root.GetComponentInChildren<StaticTexture2D>(); return (texture.FilterMode.Value, texture.MipMaps.Value); },
        // the fixture's sampler filters nearest both ways (9728), which mip-maps nothing
        file => ((int)file["samplers"]![0]!["magFilter"]! == 9728 && (int)file["samplers"]![0]!["minFilter"]! == 9728 ? TextureFilterMode.Point : (TextureFilterMode?)null, false),
        engineDefault: _ => { var fresh = GltfEngineReads.New<StaticTexture2D>(_engine); return (fresh.FilterMode.Value, fresh.MipMaps.Value); });

    [Fact]
    public void A_texture_transform_reaches_the_material() => Twice(GltfFindings.TextureTransform, "texture_transform",
        root => { var material = root.GetComponentInChildren<PBS_Metallic>(); return (material.TextureScale.Value, material.TextureOffset.Value); },
        file =>
        {
            var transform = file["materials"]![0]!["pbrMetallicRoughness"]!["baseColorTexture"]!["extensions"]!["KHR_texture_transform"]!;
            float[] offset = GltfFixtures.Floats(transform["offset"]!), scale = GltfFixtures.Floats(transform["scale"]!);
            // Resonite.Assets writes v as 1 - v, so the v offset becomes 1 - offset - scale
            return (new float2(scale[0], scale[1]), new float2(offset[0], 1 - offset[1] - scale[1]));
        },
        engineDefault: _ => { var fresh = GltfEngineReads.New<PBS_Metallic>(_engine); return (fresh.TextureScale.Value, fresh.TextureOffset.Value); });

    [Fact]
    public void A_metallic_roughness_texture_reaches_the_material_as_its_repacked_map()
    {
        var (result, path) = GltfFixtures.Write(GltfMetallicMapFixtures.Fixture, GltfCatalog, Profile);
        string mapUrl = System.Text.RegularExpressions.Regex.Match(result.Text, "StaticTexture2D as texture_0_metallic \\{ URL = \"([^\"]+)\"").Groups[1].Value;
        WithLoaded(path, root =>
        {
            var map = Assert.IsType<StaticTexture2D>(root.GetComponentInChildren<PBS_Metallic>().MetallicMap.Target);
            Assert.Equal(mapUrl, map.URL.Value?.ToString());
        });
        var (_, left) = GltfFixtures.Write(GltfMetallicMapFixtures.Fixture, GltfCatalog, Profile, GltfFindings.MetallicRoughnessTexture);
        WithLoaded(left, root => Assert.Null(root.GetComponentInChildren<PBS_Metallic>().MetallicMap.Target));
    }

    // EnsureColorSpace asks for sRGB only where the texture names no profile, so ours must survive it.
    [Fact]
    public void A_double_sided_material_keeps_its_map_linear_after_frames_run()
    {
        string variant = GltfFixtures.Variant(GltfMetallicMapFixtures.Fixture, file => file["materials"]![0]!["doubleSided"] = true);
        var (_, path) = GltfFixtures.WriteFile(variant, GltfCatalog, Profile);
        WithLoaded(path, root =>
        {
            var map = Assert.IsType<StaticTexture2D>(root.GetComponentInChildren<PBS_DualSidedMetallic>().MetallicMap.Target);
            Assert.Equal(ColorProfile.Linear, map.PreferredProfile.Value);
        });
    }

    // PBS_Metallic asks for sRGB when a texture names no profile, so this map could lose Linear.
    [Fact]
    public void A_pbs_metallic_material_keeps_its_map_linear_after_frames_run()
    {
        var (_, path) = GltfFixtures.Write(GltfMetallicMapFixtures.Fixture, GltfCatalog, Profile);
        WithLoaded(path, root =>
        {
            var map = Assert.IsType<StaticTexture2D>(root.GetComponentInChildren<PBS_Metallic>().MetallicMap.Target);
            Assert.Equal(ColorProfile.Linear, map.PreferredProfile.Value);
        });
    }

    [Theory]
    [InlineData("normal_map", false)]
    [InlineData("normal_map", true)]
    [InlineData("metallic_map_and_its_source", false)]
    [InlineData("metallic_map_and_its_source", true)]
    [InlineData("unsampled_images", false)]
    [InlineData("unsampled_images", true)]
    public void The_engine_loads_textures_uncompressed_only_when_asked(string textureCase, bool uncompressed)
    {
        var (_, path) = GltfFixtures.WriteFile(GltfTextureCases.Path(textureCase), GltfCatalog, Profile, new GltfPackageOptions { UncompressedTextures = uncompressed });
        WithLoaded(path, root =>
        {
            var textures = root.GetComponentsInChildren<StaticTexture2D>();
            Assert.Equal(GltfTextureCases.Textures(textureCase), textures.Count);
            Assert.All(textures, texture => Assert.Equal(uncompressed, texture.Uncompressed.Value));
            var others = root.GetComponentsInChildren<Component>().Where(component => component is not StaticTexture2D);
            Assert.All(others, component => Assert.False(component.GetSyncMember("Uncompressed") is Sync<bool> { Value: true }, component.GetType().Name));
        });
    }

    // The engine's decoder reads a 16-bit PNG as half floats, so a 16-bit map arrives at half precision.
    [Theory]
    [InlineData(8, TextureFormat.RGBA32)]
    [InlineData(16, TextureFormat.RGBAHalf)]
    public void The_engine_decodes_a_map_to_the_samples_written(int bitDepth, TextureFormat format)
    {
        var source = GltfMetallicMapFixtures.Source(bitDepth);
        float? factor = bitDepth == 8 ? null : 0.5f;
        var (result, path) = GltfFixtures.WriteFile(GltfMetallicMapFixtures.Variant(factor, factor, source), GltfCatalog, Profile);
        Resonite.Assets.Textures.PixelImage map = GltfMetallicMapFixtures.Map(result.Text, path, "texture_0_metallic");
        var decoded = Elements.Assets.Bitmap2D.Load(new MemoryStream(Resonite.Assets.Textures.PngFormat.Write(map)), "png", false);
        Assert.Equal(format, decoded.Format);
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
            {
                color texel = decoded.GetPixel(x, y);
                float[] held = [texel.r, texel.g, texel.b, texel.a];
                int[] samples = [.. Enumerable.Range(0, 4).Select(channel => map.Sample(x, y, channel))];
                // An 8-bit map is held as bytes, a 16-bit one as each sample rounded to a half.
                if (bitDepth == 8)
                    Assert.Equal(samples, held.Select(value => (int)Math.Round(value * map.MaxSample)));
                else
                    Assert.Equal(samples.Select(sample => (float)(Half)(sample / (float)map.MaxSample)), held);
            }
    }

    // The engine's MeshX encoder is deterministic, so a package mesh must re-encode to its own bytes.
    [Theory]
    [InlineData("morph_target_weights")]
    [InlineData("alpha_modes")]
    [InlineData("second_uv_set")]
    public void A_package_mesh_is_the_bytes_the_engine_writes_for_that_mesh(string fixture) =>
        AssertEngineMeshBytes(GltfFixtures.Write(fixture, GltfCatalog, Profile).Path);

    // The fixtures' meshes encode the same either way, a regular grid tells the encoders apart.
    [Theory]
    [InlineData(8)]
    [InlineData(64)]
    [InlineData(256)]
    public void A_grid_mesh_is_encoded_as_the_engine_encodes_it(int points)
    {
        var mesh = new Elements.Assets.MeshX();
        new Elements.Assets.Grid(mesh.AddSubmesh<Elements.Assets.TriangleSubmesh>(), new int2(points, points), false).Update();
        var plain = new MemoryStream(mesh.SaveToArray(Elements.Assets.MeshX.Encoding.Plain));
        byte[] written = Resonite.Assets.Meshes.MeshXFormat.ToArray(Resonite.Assets.Meshes.MeshXFormat.Read(plain));
        Assert.Equal(GltfEngineReads.EngineMeshBytes(written), written);
    }

    [Fact]
    public void An_lzma_package_mesh_is_read_by_the_engine_as_the_mesh_the_lz4_package_holds()
    {
        string variant = GltfFixtures.Variant("second_uv_set", _ => { });
        byte[][] lz4 = PackageMeshes(variant, Resonite.Assets.Compression.AssetEncoding.Lz4);
        byte[][] lzma = PackageMeshes(variant, Resonite.Assets.Compression.AssetEncoding.Lzma);
        Assert.NotEmpty(lzma);
        Assert.Equal(lz4.Select(GltfEngineReads.EngineMeshBytes).OrderBy(Convert.ToBase64String), lzma.Select(GltfEngineReads.EngineMeshBytes).OrderBy(Convert.ToBase64String));
        Assert.All(lzma, written => Assert.DoesNotContain(written, lz4, ByteArrays.Instance));
    }

    private static byte[][] PackageMeshes(string path, Resonite.Assets.Compression.AssetEncoding encoding)
    {
        var (_, packagePath) = GltfFixtures.WriteFile(path, GltfCatalog, Profile, new GltfPackageOptions { MeshEncoding = encoding });
        try
        {
            using var package = Resonite.Assets.Packages.ResonitePackage.Open(packagePath);
            return [.. package.AssetSignatures.Select(package.ReadAsset).Where(GltfEngineReads.IsMeshX)];
        }
        finally
        {
            File.Delete(packagePath);
        }
    }

    private sealed class ByteArrays : IEqualityComparer<byte[]>
    {
        public static ByteArrays Instance { get; } = new();
        public bool Equals(byte[]? left, byte[]? right) => left is not null && right is not null && left.AsSpan().SequenceEqual(right);
        public int GetHashCode(byte[] bytes) => bytes.Length;
    }

    private static void AssertEngineMeshBytes(string path)
    {
        try
        {
            using var package = Resonite.Assets.Packages.ResonitePackage.Open(path);
            var meshes = package.AssetSignatures.Where(signature => GltfEngineReads.IsMeshX(package.ReadAsset(signature))).ToList();
            Assert.NotEmpty(meshes);
            foreach (string signature in meshes)
            {
                byte[] written = package.ReadAsset(signature);
                Assert.Equal(GltfEngineReads.EngineMeshBytes(written), written);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    private void Twice<T>(string finding, string fixture, Func<Slot, T> read, Func<System.Text.Json.Nodes.JsonObject, T> authored, Func<System.Text.Json.Nodes.JsonObject, T> engineDefault)
    {
        var file = GltfFixtures.Json(fixture);
        T following = default!, leaving = default!;
        var (_, followingPath) = GltfFixtures.Write(fixture, GltfCatalog, Profile);
        WithLoaded(followingPath, root => following = read(root));
        var (_, leavingPath) = GltfFixtures.Write(fixture, GltfCatalog, Profile, finding);
        WithLoaded(leavingPath, root => leaving = read(root));

        T expectedAuthored = authored(file), expectedDefault = engineDefault(file);
        Assert.False(Same(expectedAuthored, expectedDefault), $"{fixture}: the author's value {Show(expectedAuthored)} is the engine default, so this test cannot fail");
        Assert.True(Same(expectedAuthored, following), $"{fixture} following the file: expected {Show(expectedAuthored)}, the engine holds {Show(following)}");
        Assert.True(Same(expectedDefault, leaving), $"{fixture} with {finding} left: expected {Show(expectedDefault)}, the engine holds {Show(leaving)}");
    }

    private void WithLoaded(string package, Action<Slot> check)
    {
        int refusedBefore = _engine.RefusedDownloads.Count;
        Slot root = _engine.LoadPackage(package);
        try
        {
            _engine.Frames(SettleFrames);
            GltfEngineReads.AssertAssetsInPackage(root, package);
            check(root);
            Assert.Equal(Array.Empty<string>(), _engine.RefusedDownloads.Skip(refusedBefore).ToArray());
        }
        finally
        {
            _engine.Remove(root);
            _engine.Frame();
            File.Delete(package);
        }
    }

    private static bool Same<T>(T expected, T actual) => expected is System.Collections.IEnumerable list && actual is System.Collections.IEnumerable other && expected is not string
        ? list.Cast<object>().SequenceEqual(other.Cast<object>())
        : EqualityComparer<T>.Default.Equals(expected, actual);

    private static string Show<T>(T value) => value is System.Collections.IEnumerable list && value is not string ? $"[{string.Join(", ", list.Cast<object>())}]" : $"{value}";
}
/// <summary>Engine type reads kept out of the test class, which xUnit reflects over before resolvers run.</summary>
internal static class GltfEngineReads
{
    // The renderer's materials in submesh order, which is the order of the mesh's primitives.
    internal static List<IAssetProvider<Material>> MaterialsInOrder(Slot root) =>
        [.. root.GetComponentInChildren<MeshRenderer>().Materials.Select(material => material)];

    internal static T New<T>(OfflineEngine engine) where T : Component, new()
    {
        T fresh = null!;
        engine.Modify(() =>
        {
            Slot scratch = engine.World.RootSlot.AddSlot("Default Probe");
            fresh = scratch.AttachComponent<T>();
        });
        return fresh;
    }

    internal static colorX Emissive(System.Text.Json.Nodes.JsonObject file, float strength)
    {
        float[] factor = GltfFixtures.Floats(file["materials"]![0]!["emissiveFactor"]!);
        return new colorX(factor[0] * strength, factor[1] * strength, factor[2] * strength, 1, ColorProfile.Linear);
    }

    // The package importer rewrites packdb URLs, so every mesh and texture must name a packaged asset.
    internal static void AssertAssetsInPackage(Slot root, string package)
    {
        using var opened = Resonite.Assets.Packages.ResonitePackage.Open(package);
        var urls = root.GetComponentsInChildren<StaticMesh>().Select(mesh => mesh.URL.Value)
            .Concat(root.GetComponentsInChildren<StaticTexture2D>().Select(texture => texture.URL.Value)).ToList();
        Assert.NotEmpty(urls);
        foreach (Uri? url in urls)
            Assert.True(url is not null && Resonite.Assets.Packages.PackageLayout.SignatureFromUrl(url.ToString()) is { } signature && opened.HasAsset(signature),
                $"{url} is not an asset of the package");
    }

    // MeshX.SaveToStream opens with BinaryWriter.Write(MAGIC_STRING): its length, then "MeshX".
    internal static bool IsMeshX(byte[] asset) => asset.Length > 6 && asset[0] == 5 && asset.AsSpan(1, 5).SequenceEqual("MeshX"u8);

    internal static byte[] EngineMeshBytes(byte[] meshX) =>
        new Elements.Assets.MeshX(new MemoryStream(meshX)).SaveToArray(Elements.Assets.MeshX.Encoding.LZ4);

    internal static TextureWrapMode Wrap(int code) => code switch { 33071 => TextureWrapMode.Clamp, 33648 => TextureWrapMode.Mirror, _ => TextureWrapMode.Repeat };
}
#endif
