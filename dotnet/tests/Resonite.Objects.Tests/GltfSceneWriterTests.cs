using System.Text.Json.Nodes;
using Resonite.Assets.Meshes;
using Resonite.Assets.Packages;
using Resonite.Code.Catalogs;
using Resonite.Objects.Import.Gltf;
using static Resonite.Objects.Tests.SaveTestSupport;

namespace Resonite.Objects.Tests;

/// <summary>The scene a glTF package holds: its node tree, transforms, meshes and images, and what it refuses.</summary>
public class GltfSceneWriterTests
{
    private static Catalog GltfCatalog { get; } = Resonite.Code.Catalogs.Catalog.Load(GltfFixtures.Catalog);

    [Fact]
    public void The_node_tree_is_the_slot_tree_with_each_mesh_on_its_node()
    {
        string text = Text(GltfFixtures.PathOf(GltfSceneFixtures.SceneParts), Without(GltfLeaveOut.Cameras));
        string[] lines = Lines(text);
        int root = Line(lines, "slot \"Root\" {"), holder = Line(lines, "slot \"Second Holder\" {"), camera = Line(lines, "slot \"Camera\" {");
        Assert.True(root < holder && holder < camera, text);
        Assert.Equal(Indent(lines[root]) + 2, Indent(lines[holder]));
        Assert.Equal(Indent(lines[root]), Indent(lines[camera]));
        Assert.Contains("MeshRenderer { Mesh = @mesh_0; Materials = [@material_0] }", lines[root + 1]);
        Assert.Contains("Position = float3(-0.0, 3, 0)", lines[holder + 1]);
        Assert.Contains("MeshRenderer { Mesh = @mesh_1; Materials = [@material_1] }", lines[holder + 2]);
    }

    [Fact]
    public void A_camera_is_refused_until_it_is_left_out()
    {
        var refused = Assert.Throws<GltfPackageException>(() => Text(GltfFixtures.PathOf(GltfSceneFixtures.SceneParts), new GltfPackageOptions()));
        Assert.Contains("1 camera", refused.Message, StringComparison.Ordinal);
        Assert.Contains(GltfLeaveOut.Cameras, refused.Message, StringComparison.Ordinal);
        var (result, package) = GltfFixtures.WriteFile(GltfFixtures.PathOf(GltfSceneFixtures.SceneParts), GltfCatalog, Profile, Without(GltfLeaveOut.Cameras));
        File.Delete(package);
        Assert.Contains("1 camera left out, as asked", result.Warnings);
    }

    [Fact]
    public void Every_primitive_of_a_mesh_keeps_its_own_material()
    {
        string text = Text(GltfFixtures.PathOf("alpha_modes"), new GltfPackageOptions());
        Assert.Contains("Materials = [@material_0, @material_1, @material_2]", text);
        Assert.Equal(3, Lines(text).Count(line => line.Contains("PBS_Metallic as material_", StringComparison.Ordinal)));
    }

    [Fact]
    public void Strips_fans_and_points_each_get_a_material_slot()
    {
        string text = Text(GltfFixtures.PathOf(GltfSceneFixtures.Primitives), new GltfPackageOptions());
        var file = GltfFixtures.Json(GltfSceneFixtures.Primitives);
        int primitives = file["meshes"]![0]!["primitives"]!.AsArray().Count;
        Assert.Contains($"Materials = [{string.Join(", ", Enumerable.Repeat("@default_material", primitives))}]", text);
    }

    [Fact]
    public void A_mesh_no_node_places_is_still_an_asset_of_the_object()
    {
        string variant = GltfFixtures.Variant(GltfSceneFixtures.SceneParts, file => file["nodes"]![0]!.AsObject().Remove("mesh"));
        string text = Text(variant, Without(GltfLeaveOut.Cameras));
        Assert.Contains("StaticMesh as mesh_1", text);
        Assert.DoesNotContain("@mesh_1", text);
    }

    [Fact]
    public void Meshes_converted_together_each_keep_their_own_data()
    {
        const int Meshes = 40;
        string variant = GltfFixtures.Variant("clean_triangle", file =>
        {
            JsonArray accessors = file["accessors"]!.AsArray();
            JsonNode positions = accessors[(int)file["meshes"]![0]!["primitives"]![0]!["attributes"]!["POSITION"]!]!;
            var meshes = new JsonArray();
            for (int mesh = 0; mesh < Meshes; mesh++)
            {
                JsonNode shortened = positions.DeepClone();
                shortened["count"] = mesh % 3 + 1;
                accessors.Add(shortened);
                var points = new JsonObject { ["mode"] = 0, ["attributes"] = new JsonObject { ["POSITION"] = accessors.Count - 1 } };
                meshes.Add(new JsonObject { ["name"] = $"Points {mesh}", ["primitives"] = new JsonArray(points) });
            }
            file["meshes"] = meshes;
        });
        var (result, path) = GltfFixtures.WriteFile(variant, GltfCatalog, Profile, new GltfPackageOptions());
        try
        {
            using ResonitePackage package = ResonitePackage.Open(path);
            for (int mesh = 0; mesh < Meshes; mesh++)
            {
                string line = Assert.Single(Lines(result.Text), line => line.Contains($"slot \"Points {mesh}\" {{ StaticMesh", StringComparison.Ordinal));
                string url = line.Split('"')[^2];
                using var asset = new MemoryStream(package.ReadAsset(PackageLayout.SignatureFromUrl(url)!));
                Assert.Equal(mesh % 3 + 1, Assert.Single(MeshXFormat.Read(asset).Submeshes)!.Indices.Length);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void A_translation_rotation_and_scale_are_mirrored_into_the_slot_exactly()
    {
        string variant = GltfFixtures.Variant("clean_triangle", file =>
        {
            file["nodes"]![0]!["translation"] = new JsonArray(0.25, -1.5, 2);
            file["nodes"]![0]!["rotation"] = new JsonArray(0.1, 0.2, 0.3, 0.9273618);
            file["nodes"]![0]!["scale"] = new JsonArray(2, 0.5, -1);
        });
        string text = Text(variant, new GltfPackageOptions());
        Assert.Contains("Position = float3(-0.25, -1.5, 2)", text);
        Assert.Contains("Rotation = floatQ(0.1, -0.2, -0.3, 0.9273618)", text);
        Assert.Contains("Scale = float3(2, 0.5, -1)", text);
    }

    [Fact]
    public void Negative_zero_and_extreme_values_are_written_as_the_file_holds_them()
    {
        string variant = GltfFixtures.Variant("clean_triangle", file => file["nodes"]![0]!["translation"] = new JsonArray(3e38f, 1e-30f, -0.0));
        Assert.Contains("Position = float3(-3E+38, 1E-30, -0.0)", Text(variant, new GltfPackageOptions()), StringComparison.Ordinal);
    }

    [Fact]
    public void A_zero_is_mirrored_as_the_mesh_and_animation_conversions_mirror_it()
    {
        string variant = GltfFixtures.Variant("clean_triangle", file =>
        {
            file["nodes"]![0]!["translation"] = new JsonArray(0, 1, 0);
            file["nodes"]![0]!["rotation"] = new JsonArray(0, 0, 0, 1);
        });
        string text = Text(variant, new GltfPackageOptions());
        Assert.Contains("Position = float3(-0.0, 1, 0)", text, StringComparison.Ordinal);
        Assert.Contains("Rotation = floatQ(0, -0.0, -0.0, 1)", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_matrix_is_decomposed_with_its_mirror_on_x()
    {
        string text = Text(GltfSceneFixtures.PlacedNegativeScale(), new GltfPackageOptions());
        // A mirrored diagonal matrix keeps its diagonal, and its negative determinant goes on X.
        Assert.Contains("Position = float3(-0.5, 0, 0)", text);
        Assert.Contains("Rotation = floatQ(0, 0, 1, 0)", text);
        Assert.Contains("Scale = float3(-1, 2, 1)", text);
    }

    [Fact]
    public void A_sheared_matrix_is_refused()
    {
        string variant = GltfFixtures.Variant("clean_triangle", file => file["nodes"]![0]!["matrix"] = new JsonArray(1, 0, 0, 0, 0.5, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1));
        var refused = Assert.Throws<GltfPackageException>(() => Text(variant, new GltfPackageOptions()));
        Assert.Contains("shears", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_skew_against_a_short_axis_is_rebuilt_within_float_rounding()
    {
        string variant = GltfFixtures.Variant("clean_triangle", file => file["nodes"]![0]!["matrix"] = new JsonArray(1.5, 0, 0, 0, 1.6875e-7, 0.0625, 0, 0, 0, 0, 1.5, 0, 0, 0, 0, 1));
        var (result, package) = GltfFixtures.WriteFile(variant, GltfCatalog, Profile, new GltfPackageOptions());
        File.Delete(package);
        Assert.Empty(result.NodeLosses!);
        Assert.Contains("Scale = float3(1.5, 0.0625, 1.5)", result.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_shear_past_float_rounding_is_refused_until_it_is_accepted_and_then_counted()
    {
        string variant = GltfFixtures.Variant("clean_triangle", file => file["nodes"]![0]!["matrix"] = new JsonArray(1, 0, 0, 0, 5e-6, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1));
        var refused = Assert.Throws<GltfPackageException>(() => Text(variant, new GltfPackageOptions()));
        Assert.Contains(GltfNodeLosses.MatrixShear, refused.Message, StringComparison.Ordinal);

        var (result, package) = GltfFixtures.WriteFile(variant, GltfCatalog, Profile, new GltfPackageOptions { NodeLosses = [GltfNodeLosses.MatrixShear] });
        File.Delete(package);
        Assert.Equal(1, Assert.Single(result.NodeLosses!).Count);
        Assert.Contains(result.Warnings, warning => warning.StartsWith("node-matrix-shear: 1 node ", StringComparison.Ordinal) && warning.Contains("2.5E-06", StringComparison.Ordinal));
    }

    [Fact]
    public void Accepting_the_node_loss_does_not_let_a_real_shear_through()
    {
        string variant = GltfFixtures.Variant("clean_triangle", file => file["nodes"]![0]!["matrix"] = new JsonArray(1, 0, 0, 0, 0.5, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1));
        var refused = Assert.Throws<GltfPackageException>(() => Text(variant, new GltfPackageOptions { NodeLosses = [GltfNodeLosses.MatrixShear] }));
        Assert.Contains("shears", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_projective_matrix_is_refused()
    {
        string variant = GltfFixtures.Variant("clean_triangle", file => file["nodes"]![0]!["matrix"] = new JsonArray(1, 0, 0, 0.5, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1));
        var refused = Assert.Throws<GltfPackageException>(() => Text(variant, new GltfPackageOptions()));
        Assert.Contains("not an affine transform", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_node_in_no_scene_is_refused_by_name()
    {
        var refused = Assert.Throws<GltfPackageException>(() => Text(GltfFixtures.PathOf("negative_scale_node"), new GltfPackageOptions()));
        Assert.Contains("1 node (Unplaced) is in no scene", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_second_scene_is_refused()
    {
        string variant = GltfFixtures.Variant("clean_triangle", file => file["scenes"]!.AsArray().Add(new JsonObject { ["nodes"] = new JsonArray(0) }));
        var refused = Assert.Throws<GltfPackageException>(() => Text(variant, new GltfPackageOptions()));
        Assert.Contains("2 scenes", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_node_with_two_parents_is_refused()
    {
        string variant = GltfFixtures.Variant(GltfSceneFixtures.SceneParts, file => file["nodes"]![2]!["children"] = new JsonArray(0));
        var refused = Assert.Throws<GltfPackageException>(() => Text(variant, Without(GltfLeaveOut.Cameras)));
        Assert.Contains("node 0 has two parents, 1 and 2", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_texture_extension_is_refused()
    {
        string variant = GltfFixtures.Variant("normal_scale", file => file["textures"]![0]!["extensions"] = new JsonObject { ["EXT_texture_webp"] = new JsonObject { ["source"] = 0 } });
        var refused = Assert.Throws<GltfPackageException>(() => Text(variant, new GltfPackageOptions()));
        Assert.Contains("texture 0 uses EXT_texture_webp", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_animation_with_no_channel_the_converter_can_hold_is_refused()
    {
        string variant = GltfFixtures.Variant("clean_triangle", file => file["animations"] = new JsonArray(new JsonObject { ["channels"] = new JsonArray(), ["samplers"] = new JsonArray() }));
        var refused = Assert.Throws<GltfPackageException>(() => Text(variant, new GltfPackageOptions()));
        Assert.Contains("animation animation 0:", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_unknown_node_extension_is_refused()
    {
        string variant = GltfFixtures.Variant("clean_triangle", file => file["nodes"]![0]!["extensions"] = new JsonObject { ["EXT_mesh_gpu_instancing"] = new JsonObject() });
        var refused = Assert.Throws<GltfPackageException>(() => Text(variant, new GltfPackageOptions()));
        Assert.Contains("EXT_mesh_gpu_instancing", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_reason_is_reported_together()
    {
        string variant = GltfFixtures.Variant(GltfSceneFixtures.SceneParts, file => file["nodes"]![0]!["extensions"] = new JsonObject { ["EXT_mesh_gpu_instancing"] = new JsonObject() });
        var refused = Assert.Throws<GltfPackageException>(() => Text(variant, new GltfPackageOptions()));
        Assert.Equal(2, refused.Reasons.Count);
    }

    [Fact]
    public void Each_image_no_material_samples_is_held_by_a_texture_of_its_own()
    {
        string variant = GltfSceneFixtures.WithUnusedImages("normal_scale");
        string text = Text(variant, new GltfPackageOptions());
        Assert.Contains("StaticTexture2D as image_1 { URL = ", text);
        Assert.Contains("StaticTexture2D as image_2 { URL = ", text);
        Assert.Contains("(no material samples it)", text);
    }

    [Fact]
    public void Images_no_material_samples_are_left_out_when_asked_and_sampled_ones_stay()
    {
        string variant = GltfSceneFixtures.WithUnusedImages("normal_scale");
        string kept = Text(variant, new GltfPackageOptions());
        var (result, package) = GltfFixtures.WriteFile(variant, GltfCatalog, Profile, new GltfPackageOptions { LeaveOut = new HashSet<string> { GltfLeaveOut.UnsampledImages } });
        File.Delete(package);
        Assert.DoesNotContain("StaticTexture2D as image_1", result.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("StaticTexture2D as image_2", result.Text, StringComparison.Ordinal);
        Assert.Contains("2 images no material samples left out, as asked", result.Warnings);
        int sampled = System.Text.RegularExpressions.Regex.Matches(kept, "StaticTexture2D as texture_").Count;
        Assert.True(sampled > 0);
        Assert.Equal(sampled, System.Text.RegularExpressions.Regex.Matches(result.Text, "StaticTexture2D as texture_").Count);
    }

    [Fact]
    public void A_mesh_is_not_chosen()
    {
        var options = new GltfPackageOptions { Mesh = new Resonite.Assets.Gltf.GltfMeshOptions { MeshIndex = 0 } };
        var refused = Assert.Throws<GltfPackageException>(() => Text(GltfFixtures.PathOf("clean_triangle"), options));
        Assert.Contains("every mesh", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_unknown_part_to_leave_out_is_refused()
    {
        var refused = Assert.Throws<GltfPackageException>(() => Text(GltfFixtures.PathOf("clean_triangle"), Without("skins")));
        Assert.Contains("cameras, lights", refused.Message, StringComparison.Ordinal);
    }

    private static GltfPackageOptions Without(params string[] parts) => new() { LeaveOut = parts.ToHashSet() };

    private static string Text(string path, GltfPackageOptions options)
    {
        var (result, package) = GltfFixtures.WriteFile(path, GltfCatalog, Profile, options);
        File.Delete(package);
        return result.Text;
    }

    private static string[] Lines(string text) => text.Split('\n').Select(line => line.TrimEnd('\r')).ToArray();

    private static int Line(string[] lines, string content) => Array.FindIndex(lines, line => line.Trim() == content);

    private static int Indent(string line) => line.Length - line.TrimStart().Length;
}
