using Resonite.Code.Catalogs;
using Resonite.Objects.Import.Gltf;
using static Resonite.Objects.Tests.SaveTestSupport;

namespace Resonite.Objects.Tests;

/// <summary>The override that marks every imported texture Uncompressed, and the default that marks none.</summary>
public class GltfUncompressedTextureTests
{
    private static Catalog GltfCatalog { get; } = Resonite.Code.Catalogs.Catalog.Load(GltfFixtures.Catalog);

    [Theory]
    [MemberData(nameof(GltfTextureCases.Names), MemberType = typeof(GltfTextureCases))]
    public void The_default_marks_no_texture_uncompressed(string textureCase)
    {
        var (result, _) = GltfFixtures.WriteFile(GltfTextureCases.Path(textureCase), GltfCatalog, Profile, new GltfPackageOptions());
        Assert.Contains("StaticTexture2D as ", result.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Uncompressed", result.Text, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(GltfTextureCases.Names), MemberType = typeof(GltfTextureCases))]
    public void The_flag_marks_every_imported_texture_and_nothing_else(string textureCase)
    {
        var (result, _) = GltfFixtures.WriteFile(GltfTextureCases.Path(textureCase), GltfCatalog, Profile, new GltfPackageOptions { UncompressedTextures = true });
        string[] lines = result.Text.Split('\n');
        string[] textures = [.. lines.Where(line => line.Contains("StaticTexture2D as ", StringComparison.Ordinal))];
        Assert.Equal(GltfTextureCases.Textures(textureCase), textures.Length);
        Assert.All(textures, line => Assert.Contains("; Uncompressed = true }", line, StringComparison.Ordinal));
        Assert.Equal(textures.Length, lines.Count(line => line.Contains("Uncompressed", StringComparison.Ordinal)));
    }
}
