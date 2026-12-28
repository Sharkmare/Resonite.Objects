using System.Text.Json.Nodes;
using Resonite.Code.Catalogs;
using Resonite.Objects.Import.Gltf;
using static Resonite.Objects.Tests.SaveTestSupport;

namespace Resonite.Objects.Tests;

/// <summary>What the glTF package writer writes and refuses, read from its Resonite Code.</summary>
public class GltfPackageWriterTests
{
    private static Catalog GltfCatalog { get; } = Resonite.Code.Catalogs.Catalog.Load(GltfFixtures.Catalog);

    [Fact]
    public void Every_finding_it_handles_is_one_the_import_catalog_says_a_package_can_avoid()
    {
        var findings = JsonNode.Parse(File.ReadAllText(GltfFixtures.FindingsCatalog))!["findings"]!.AsArray()
            .ToDictionary(finding => (string)finding!["id"]!, finding => (string?)finding!["package"]?["route"]);
        foreach (string id in GltfFindings.All)
        {
            Assert.True(findings.TryGetValue(id, out string? route), $"{id} is not in the import findings catalog");
            Assert.True(route is "format-can" or "partly" or "avoids", $"{id} has package route {route}");
        }
    }

    [Fact]
    public void A_finding_it_does_not_handle_is_refused_by_name()
    {
        var refused = Assert.Throws<GltfPackageException>(() => Text("clean_triangle", "bone-influences-over-4"));
        Assert.Contains("bone-influences-over-4", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_primitive_without_a_material_gets_the_specification_default()
    {
        string text = Text("clean_triangle");
        Assert.Contains("PBS_Metallic as default_material { AlbedoColor = colorX(1, 1, 1, 1, Linear); Metallic = 1; Smoothness = 0;", text);
    }

    [Fact]
    public void A_double_sided_cutout_uses_the_dual_sided_alpha_clip()
    {
        string variant = GltfFixtures.Variant("double_sided", file => { Material(file)["alphaMode"] = "MASK"; Material(file)["alphaCutoff"] = 0.3; });
        string text = Text(variant, fromPath: true);
        Assert.Contains("PBS_DualSidedMetallic as material_0", text);
        Assert.Contains("Culling = Off; AlphaHandling = AlphaClip; AlphaClip = 0.3", text);
    }

    [Fact]
    public void A_double_sided_blended_material_is_refused_until_one_part_is_left()
    {
        string variant = GltfFixtures.Variant("double_sided", file => Material(file)["alphaMode"] = "BLEND");
        var refused = Assert.Throws<GltfPackageException>(() => Text(variant, fromPath: true));
        Assert.Contains(GltfFindings.AlphaMode, refused.Message, StringComparison.Ordinal);
        Assert.Contains(GltfFindings.DoubleSided, refused.Message, StringComparison.Ordinal);
        Assert.Contains("PBS_Metallic as material_0", Text(variant, fromPath: true, GltfFindings.DoubleSided));
        Assert.Contains("BlendMode = Alpha", Text(variant, fromPath: true, GltfFindings.DoubleSided));
        Assert.Contains("PBS_DualSidedMetallic as material_0", Text(variant, fromPath: true, GltfFindings.AlphaMode));
    }

    [Fact]
    public void A_double_sided_material_on_a_second_uv_set_is_refused()
    {
        string variant = GltfFixtures.Variant("second_uv_set", file => Material(file)["doubleSided"] = true);
        var refused = Assert.Throws<GltfPackageException>(() => Text(variant, fromPath: true));
        Assert.Contains("no dual-sided multi-UV material", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_multi_uv_material_writes_each_map_with_its_set()
    {
        string text = Text("second_uv_set");
        Assert.Contains("PBS_MultiUV_Metallic as material_0", text);
        Assert.Contains("AlbedoTexture = @texture_0; AlbedoUV = 1; AlbedoScale = float2(1, 1); AlbedoOffset = float2(0, 0)", text);
        Assert.Contains("Culling = Back", text);
    }

    [Fact]
    public void An_unlit_material_on_a_second_uv_set_is_refused()
    {
        string variant = GltfFixtures.Variant("second_uv_set", file => Material(file)["extensions"] = new JsonObject { ["KHR_materials_unlit"] = new JsonObject() });
        var refused = Assert.Throws<GltfPackageException>(() => Text(variant, fromPath: true));
        Assert.Contains("UnlitMaterial samples only the first", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_unlit_material_keeps_its_colour_blend_and_sides()
    {
        string text = Text("unlit");
        Assert.Contains("UnlitMaterial as material_0 { TintColor = colorX(1, 1, 1, 1, Linear); BlendMode = Opaque; Sidedness = Front }", text);
    }

    [Theory]
    [InlineData(false, "PBS_Metallic")]
    [InlineData(true, "PBS_DualSidedMetallic")]
    public void An_occlusion_map_is_marked_linear(bool doubleSided, string type)
    {
        string variant = GltfFixtures.Variant("occlusion_texture", file => Material(file)["doubleSided"] = doubleSided);
        string text = Text(variant, fromPath: true);
        Assert.Contains($"{type} as ", text, StringComparison.Ordinal);
        var occlusion = System.Text.RegularExpressions.Regex.Match(text, @"OcclusionMap = @(\w+)");
        Assert.True(occlusion.Success, "the material has no OcclusionMap");
        Assert.Matches($"StaticTexture2D as {occlusion.Groups[1].Value} {{ URL = \"[^\"]+\"; PreferredProfile = Linear[; ]", text);
    }

    [Fact]
    public void An_occlusion_strength_is_refused()
    {
        string variant = GltfFixtures.Variant("occlusion_texture", file => Material(file)["occlusionTexture"]!["strength"] = 0.5);
        var refused = Assert.Throws<GltfPackageException>(() => Text(variant, fromPath: true));
        Assert.Contains("occlusion strength is 0.5", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_rotated_texture_transform_is_refused()
    {
        string variant = GltfFixtures.Variant("texture_transform", file =>
            Material(file)["pbrMetallicRoughness"]!["baseColorTexture"]!["extensions"]!["KHR_texture_transform"]!["rotation"] = 0.5);
        var refused = Assert.Throws<GltfPackageException>(() => Text(variant, fromPath: true));
        Assert.Contains("no texture rotation", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_unknown_material_extension_is_refused_until_left()
    {
        string variant = GltfFixtures.Variant("normal_scale", file => Material(file)["extensions"] = new JsonObject { ["KHR_materials_clearcoat"] = new JsonObject() });
        var refused = Assert.Throws<GltfPackageException>(() => Text(variant, fromPath: true));
        Assert.Contains("KHR_materials_clearcoat", refused.Message, StringComparison.Ordinal);
        Assert.Contains("PBS_Metallic as material_0", Text(variant, fromPath: true, GltfFindings.MaterialExtension));
    }

    [Fact]
    public void A_sampler_that_filters_each_way_differently_is_refused()
    {
        string variant = GltfFixtures.Variant("sampler_filter", file => file["samplers"]![0]!["minFilter"] = 9987);
        var refused = Assert.Throws<GltfPackageException>(() => Text(variant, fromPath: true));
        Assert.Contains("one filter mode for both", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_trilinear_sampler_keeps_its_mip_maps()
    {
        string variant = GltfFixtures.Variant("sampler_filter", file => { file["samplers"]![0]!["magFilter"] = 9729; file["samplers"]![0]!["minFilter"] = 9987; });
        string text = Text(variant, fromPath: true);
        Assert.Contains("FilterMode = Trilinear", text);
        Assert.DoesNotContain("MipMaps", text);
    }

    [Fact]
    public void A_skinned_mesh_lists_its_joint_slots_in_skin_order_and_the_root_carries_the_rig()
    {
        string text = Text("gltf/skinned");
        Assert.Contains("slot \"Hips\" as joint_0 {", text, StringComparison.Ordinal);
        Assert.Contains("slot \"Spine\" as joint_1 {", text, StringComparison.Ordinal);
        Assert.Contains("as joint_2 {", text, StringComparison.Ordinal);
        Assert.Contains("SkinnedMeshRenderer as skinned_3 {", text, StringComparison.Ordinal);
        Assert.Contains("BoundsComputeMethod = Static; Bones = [@joint_0, @joint_1, @joint_2]", text, StringComparison.Ordinal);
        Assert.Contains("  Rig { Bones = [@joint_0, @joint_1, @joint_2] }", text, StringComparison.Ordinal);
        Assert.Contains("  MeshRendererMaterialRelay { Renderers = [@skinned_3] }", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_scene_without_skins_has_no_rig()
    {
        string text = Text("gltf/primitives");
        Assert.DoesNotContain("Rig {", text, StringComparison.Ordinal);
        Assert.DoesNotContain("MeshRendererMaterialRelay", text, StringComparison.Ordinal);
    }

    [Fact]
    public void One_mesh_placed_with_two_skins_is_written_once_per_skin()
    {
        var (result, meshes) = WriteAndReadMeshes(GltfSceneFixtures.SkinnedTwice());
        Assert.Contains("SkinnedMeshRenderer as skinned_3 { Mesh = @mesh_0_skin_0;", result.Text, StringComparison.Ordinal);
        Assert.Contains("Bones = [@joint_0, @joint_1, @joint_2]", result.Text, StringComparison.Ordinal);
        Assert.Contains("SkinnedMeshRenderer as skinned_4 { Mesh = @mesh_0_skin_1;", result.Text, StringComparison.Ordinal);
        Assert.Contains("Bones = [@joint_2, @joint_1, @joint_0]", result.Text, StringComparison.Ordinal);
        Assert.Contains("  MeshRendererMaterialRelay { Renderers = [@skinned_3, @skinned_4] }", result.Text, StringComparison.Ordinal);
        Assert.Equal(2, meshes.Count);
        var first = meshes["mesh_0_skin_0"];
        var second = meshes["mesh_0_skin_1"];
        Assert.Equal(3, first.Bones.Count);
        Assert.Equal(first.Bones.Select(bone => bone.Name).Reverse(), second.Bones.Select(bone => bone.Name));
        Assert.Equal(first.Positions, second.Positions);
        Assert.Equal(first.BoneBindings, second.BoneBindings);
        Assert.Contains(result.Warnings, warning => warning.StartsWith(GltfReportFindings.MeshWrittenPerSkin, StringComparison.Ordinal));
    }

    [Fact]
    public void One_mesh_placed_with_a_skin_and_without_one_is_written_both_ways()
    {
        var (result, meshes) = WriteAndReadMeshes(GltfSceneFixtures.SkinnedAndStatic());
        Assert.Contains("SkinnedMeshRenderer as skinned_3 { Mesh = @mesh_0_skin_0;", result.Text, StringComparison.Ordinal);
        Assert.Contains("MeshRenderer { Mesh = @mesh_0_no_skin;", result.Text, StringComparison.Ordinal);
        Assert.Contains("  MeshRendererMaterialRelay { Renderers = [@skinned_3] }", result.Text, StringComparison.Ordinal);
        var skinned = meshes["mesh_0_skin_0"];
        var unskinned = meshes["mesh_0_no_skin"];
        Assert.Equal(3, skinned.Bones.Count);
        Assert.NotNull(skinned.BoneBindings);
        Assert.Empty(unskinned.Bones);
        Assert.Null(unskinned.BoneBindings);
        Assert.Equal(skinned.Positions, unskinned.Positions);
        Assert.Equal(skinned.Normals, unskinned.Normals);
        Assert.Contains(result.MeshLosses, loss => loss.Name == Resonite.Assets.Gltf.GltfToMesh.UnskinnedJoints && loss.Count > 0);
        Assert.Contains(result.Warnings, warning => warning.StartsWith(GltfReportFindings.MeshWrittenPerSkin, StringComparison.Ordinal) && warning.Contains("without a skin", StringComparison.Ordinal));
    }

    [Fact]
    public void A_mesh_with_joints_placed_only_without_a_skin_is_still_refused()
    {
        string variant = GltfFixtures.Variant("gltf/skinned", file => file["nodes"]![3]!.AsObject().Remove("skin"));
        var refused = Assert.Throws<GltfPackageException>(() => Text(variant, fromPath: true));
        Assert.Contains(Resonite.Assets.Gltf.GltfToMesh.UnskinnedJoints, refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Morph_target_weights_prefer_the_node_over_the_mesh()
    {
        string variant = GltfFixtures.Variant("morph_target_weights", file => file["nodes"]![0]!["weights"] = new JsonArray(0.25, 0.75));
        Assert.Contains("BlendShapeWeights = [0.25, 0.75]", Text(variant, fromPath: true));
    }

    [Fact]
    public void Lzma_mesh_encoding_writes_other_bytes_that_decode_to_the_same_mesh()
    {
        string variant = GltfFixtures.Variant("second_uv_set", _ => { });
        var lz4 = MeshAssets(variant, Resonite.Assets.Compression.AssetEncoding.Lz4);
        var lzma = MeshAssets(variant, Resonite.Assets.Compression.AssetEncoding.Lzma);
        Assert.Equal(lz4.Keys.Order(), lzma.Keys.Order());
        foreach (string id in lz4.Keys)
        {
            Assert.False(lz4[id].AsSpan().SequenceEqual(lzma[id]), $"{id} is written the same under both encodings");
            var fromLz4 = Resonite.Assets.Meshes.MeshXFormat.Read(new MemoryStream(lz4[id]));
            var fromLzma = Resonite.Assets.Meshes.MeshXFormat.Read(new MemoryStream(lzma[id]));
            Assert.Equal(fromLz4.Positions, fromLzma.Positions);
            Assert.Equal(fromLz4.VertexCount, fromLzma.VertexCount);
        }
    }

    private static Dictionary<string, byte[]> MeshAssets(string path, Resonite.Assets.Compression.AssetEncoding encoding)
    {
        var (result, package) = GltfFixtures.WriteFile(path, GltfCatalog, Profile, new GltfPackageOptions { MeshEncoding = encoding });
        try
        {
            using var opened = Resonite.Assets.Packages.ResonitePackage.Open(package);
            return System.Text.RegularExpressions.Regex.Matches(result.Text, "StaticMesh as (\\w+) \\{ URL = \"([^\"]+)\" \\}")
                .ToDictionary(match => match.Groups[1].Value, match => opened.ReadAsset(Resonite.Assets.Packages.PackageLayout.SignatureFromUrl(match.Groups[2].Value)!));
        }
        finally
        {
            File.Delete(package);
        }
    }

    [Fact]
    public void Unused_vertices_are_left_out_only_when_the_command_line_asks()
    {
        var kept = ImportUnused();
        var left = ImportUnused("--leave-out-unused-vertices");

        Assert.Equal(17, kept.VertexCount);
        Assert.Equal(10, left.VertexCount);
        Assert.Equal(Corners(kept), Corners(left));

        static IEnumerable<Resonite.Assets.Values.Float3> Corners(Resonite.Assets.Meshes.Mesh mesh) =>
            mesh.Submeshes.SelectMany(submesh => submesh!.Indices).Select(index => mesh.Positions[index]).ToArray();
    }

    private static Resonite.Assets.Meshes.Mesh ImportUnused(params string[] flags)
    {
        string package = Path.Combine(Path.GetTempPath(), $"unused_{Guid.NewGuid():N}.resonitepackage");
        string text = Path.ChangeExtension(package, ".rcode");
        try
        {
            string[] arguments = ["import-gltf", GltfFixtures.PathOf("gltf/shared_vertices_partly_used"), "--out", package, "--text", text,
                "--profile", RepositoryPaths.Profile, "--catalog", GltfFixtures.Catalog, "--allow-mesh-loss", "bone-influences-over-4,line-primitives"];
            var errors = new StringWriter();
            int exit = Resonite.Objects.Cli.Program.Run([.. arguments, .. flags], new StringWriter(), errors);
            Assert.True(exit == Resonite.Objects.Cli.Program.Saved, errors.ToString());
            return Assert.Single(ReadMeshes(File.ReadAllText(text), package)).Value;
        }
        finally
        {
            File.Delete(package);
            File.Delete(text);
        }
    }

    private static Dictionary<string, Resonite.Assets.Meshes.Mesh> ReadMeshes(string text, string package)
    {
        using var opened = Resonite.Assets.Packages.ResonitePackage.Open(package);
        return System.Text.RegularExpressions.Regex.Matches(text, "StaticMesh as (\\w+) \\{ URL = \"([^\"]+)\" \\}")
            .ToDictionary(match => match.Groups[1].Value,
                match => Resonite.Assets.Meshes.MeshXFormat.Read(new MemoryStream(opened.ReadAsset(Resonite.Assets.Packages.PackageLayout.SignatureFromUrl(match.Groups[2].Value)!))));
    }

    private static JsonObject Material(JsonObject file) => file["materials"]![0]!.AsObject();

    private static (GltfPackageResult Result, Dictionary<string, Resonite.Assets.Meshes.Mesh> Meshes) WriteAndReadMeshes(string path)
    {
        var (result, package) = GltfFixtures.WriteFile(path, GltfCatalog, Profile, new GltfPackageOptions());
        try
        {
            return (result, ReadMeshes(result.Text, package));
        }
        finally
        {
            File.Delete(package);
        }
    }

    private static string Text(string fixture, params string[] leave) => Text(fixture, fromPath: false, leave);

    private static string Text(string fixtureOrPath, bool fromPath, params string[] leave)
    {
        var (result, package) = fromPath
            ? GltfFixtures.WriteFile(fixtureOrPath, GltfCatalog, Profile, leave)
            : GltfFixtures.Write(fixtureOrPath, GltfCatalog, Profile, leave);
        File.Delete(package);
        return result.Text;
    }
}
