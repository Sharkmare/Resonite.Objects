using System.Text.Json;
using Resonite.Assets.Gltf;

namespace Resonite.Objects.Import.Gltf;

internal static class GltfMeshCopies
{
    public static IReadOnlyDictionary<int, SortedSet<int>> PlacingSkins(GltfFile file)
    {
        var skins = new Dictionary<int, SortedSet<int>>();
        for (int node = 0; node < file.Count("nodes"); node++)
        {
            JsonElement description = file.Item("nodes", node);
            if (!description.TryGetProperty("mesh", out JsonElement placed))
                continue;
            if (!skins.TryGetValue(placed.GetInt32(), out SortedSet<int>? placing))
                skins[placed.GetInt32()] = placing = [];
            placing.Add(description.TryGetProperty("skin", out JsonElement skin) ? skin.GetInt32() : GltfMeshOptions.NoSkin);
        }
        return skins;
    }

    public static bool HasJoints(GltfFile file, int meshIndex) =>
        file.Item("meshes", meshIndex).GetProperty("primitives").EnumerateArray()
            .Any(primitive => primitive.GetProperty("attributes").EnumerateObject().Any(attribute => attribute.Name.StartsWith("JOINTS_", StringComparison.Ordinal)));
}
