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
