namespace Resonite.Objects.Tests;

/// <summary>Packages with each kind of texture the import writes: sampled, normal, metallic, occlusion.</summary>
internal static class GltfTextureCases
{
    private static readonly Dictionary<string, (Func<string> Path, int Textures)> Cases = new()
    {
        ["normal_map"] = (() => GltfFixtures.PathOf("normal_scale"), 1),
        ["occlusion_map_and_its_source"] = (() => GltfFixtures.PathOf("occlusion_texture"), 2),
        ["metallic_map_and_its_source"] = (() => GltfFixtures.PathOf(GltfMetallicMapFixtures.Fixture), 2),
        ["unsampled_images"] = (() => GltfSceneFixtures.WithUnusedImages("normal_scale"), 3),
    };

    private static readonly Dictionary<string, string> Paths = [];

    public static TheoryData<string> Names => [.. Cases.Keys];

    public static string Path(string name)
    {
        if (!Paths.TryGetValue(name, out string? path))
            Paths[name] = path = Cases[name].Path();
        return path;
    }

    public static int Textures(string name) => Cases[name].Textures;
}
