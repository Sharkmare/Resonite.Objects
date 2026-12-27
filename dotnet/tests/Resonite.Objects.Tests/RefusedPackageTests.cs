using System.Text.Json.Nodes;
using Resonite.Objects.Import.Fbx;
using Resonite.Objects.Import.Gltf;
using static Resonite.Objects.Tests.SaveTestSupport;

namespace Resonite.Objects.Tests;

public class RefusedPackageTests
{
    private static Resonite.Code.Catalogs.Catalog GltfCatalog { get; } = Resonite.Code.Catalogs.Catalog.Load(GltfFixtures.Catalog);

    [Fact]
    public void A_refused_glTF_import_leaves_the_target_as_it_was() =>
        AssertUntouched<GltfPackageException>(package => GltfPackageWriter.Write(GltfFixtures.PathOf("gltf/normalized_texcoords"), package, GltfCatalog, Profile, new GltfPackageOptions()));

    [Fact]
    public void Node_and_material_refusals_come_before_any_mesh_is_converted()
    {
        string variant = GltfFixtures.Variant("gltf/normalized_texcoords", file =>
        {
            AddShearedNode(file);
            file["materials"] = new JsonArray(new JsonObject { ["name"] = "Coated", ["extensions"] = new JsonObject { ["KHR_materials_clearcoat"] = new JsonObject() } });
            file["meshes"]![0]!["primitives"]![0]!["material"] = 0;
        });
        string message = Refusal(variant);
        Assert.Contains("shears", message, StringComparison.Ordinal);
        Assert.Contains("KHR_materials_clearcoat", message, StringComparison.Ordinal);
        Assert.DoesNotContain("Mesh.AllowedLosses", message, StringComparison.Ordinal);
    }

    [Fact]
    public void Node_and_animation_refusals_are_reported_together()
    {
        string message = Refusal(GltfFixtures.Variant("gltf/animation_lossy", AddShearedNode));
        Assert.Contains("shears", message, StringComparison.Ordinal);
        Assert.Contains("AnimationLosses", message, StringComparison.Ordinal);
    }

    private static void AddShearedNode(JsonObject file)
    {
        var nodes = file["nodes"]!.AsArray();
        nodes.Add(new JsonObject { ["name"] = "Sheared", ["matrix"] = new JsonArray(1, 0, 0, 0, 0.5, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1) });
        file["scenes"]![0]!["nodes"]!.AsArray().Add(nodes.Count - 1);
    }

    private static string Refusal(string gltf)
    {
        var refused = Assert.Throws<GltfPackageException>(() => GltfFixtures.WriteFile(gltf, GltfCatalog, Profile));
        return refused.Message;
    }

    [Fact]
    public void A_refused_FBX_import_leaves_the_target_as_it_was() =>
        AssertUntouched<FbxPackageException>(package => FbxPackageWriter.Write(FbxFixtures.FixturePath("scene_animation"), package, GltfCatalog, Profile,
            new FbxPackageOptions { LeaveOut = new HashSet<string> { FbxLeaveOut.Materials, FbxLeaveOut.CamerasAndLights } }));

    private static void AssertUntouched<TRefusal>(Action<string> import) where TRefusal : Exception
    {
        var folder = Directory.CreateTempSubdirectory("refused_package_");
        try
        {
            string existing = Path.Combine(folder.FullName, "existing.resonitepackage");
            File.WriteAllText(existing, "earlier package");
            Assert.Throws<TRefusal>(() => import(existing));
            Assert.Equal("earlier package", File.ReadAllText(existing));

            Assert.Throws<TRefusal>(() => import(Path.Combine(folder.FullName, "new.resonitepackage")));
            Assert.Equal([existing], Directory.GetFiles(folder.FullName));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
