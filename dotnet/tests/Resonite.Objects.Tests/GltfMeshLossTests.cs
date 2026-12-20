using Resonite.Assets.Gltf;
using Resonite.Code.Catalogs;
using Resonite.Objects.Cli;
using Resonite.Objects.Import.Gltf;
using static Resonite.Objects.Tests.SaveTestSupport;

namespace Resonite.Objects.Tests;

/// <summary>A loss of Resonite.Assets' mesh converter refuses the package until it is accepted by name.</summary>
public class GltfMeshLossTests
{
    // Resonite.Assets' fixture whose texture coordinates lose 2 values to the V flip.
    private const string FlipRoundingFixture = "gltf/normalized_texcoords";

    private static Catalog GltfCatalog { get; } = Resonite.Code.Catalogs.Catalog.Load(GltfFixtures.Catalog);

    [Fact]
    public void A_mesh_loss_is_refused_by_name_until_it_is_accepted()
    {
        var refused = Assert.Throws<GltfPackageException>(() => Write(new GltfPackageOptions()));
        Assert.Contains(GltfToMesh.UvFlipRounding + " (2)", refused.Message, StringComparison.Ordinal);
        Assert.Contains("Mesh.AllowedLosses", refused.Message, StringComparison.Ordinal);

        var result = Write(new GltfPackageOptions { Mesh = new GltfMeshOptions { AllowedLosses = [GltfToMesh.UvFlipRounding] } });
        var loss = Assert.Single(result.MeshLosses);
        Assert.Equal((GltfToMesh.UvFlipRounding, 2), (loss.Name, loss.Count));
        Assert.False(result.Check.HasErrors);
    }

    [Fact]
    public void An_unknown_mesh_loss_is_refused_before_anything_is_written()
    {
        var refused = Assert.Throws<GltfPackageException>(() => Write(new GltfPackageOptions { Mesh = new GltfMeshOptions { AllowedLosses = ["uv-flip"] } }));
        Assert.Contains("uv-flip is not a mesh loss", refused.Message, StringComparison.Ordinal);
        Assert.Contains(GltfToMesh.UvFlipRounding, refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_command_line_refuses_a_mesh_loss_cleanly_and_writes_once_it_is_accepted()
    {
        string package = Path.Combine(Path.GetTempPath(), $"mesh_loss_{Guid.NewGuid():N}.resonitepackage");
        string[] common = ["import-gltf", GltfFixtures.PathOf(FlipRoundingFixture), "--out", package, "--profile", RepositoryPaths.Profile, "--catalog", GltfFixtures.Catalog];
        try
        {
            var errors = new StringWriter();
            Assert.Equal(Program.FoundErrors, Program.Run(common, new StringWriter(), errors));
            Assert.Contains(GltfToMesh.UvFlipRounding, errors.ToString(), StringComparison.Ordinal);

            Assert.Equal(Program.Saved, Program.Run([.. common, "--allow-mesh-loss", GltfToMesh.UvFlipRounding], new StringWriter(), new StringWriter()));
            Assert.True(new FileInfo(package).Length > 0);
        }
        finally
        {
            File.Delete(package);
        }
    }

    private static GltfPackageResult Write(GltfPackageOptions options)
    {
        var (result, package) = GltfFixtures.WriteFile(GltfFixtures.PathOf(FlipRoundingFixture), GltfCatalog, Profile, options);
        File.Delete(package);
        return result;
    }
}
