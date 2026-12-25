using System.Text.Json.Nodes;

namespace Resonite.Objects.Tests;

/// <summary>The scene fixtures, and the variants of import check fixtures that place what they leave out.</summary>
internal static class GltfSceneFixtures
{
    public const string SceneParts = "gltf/scene_parts";
    public const string Primitives = "gltf/primitives";

    // 1x1 PNGs of colours no fixture image has, so the package keeps each as an asset of its own.
    public static string OnePixelPng(byte red) => Convert.ToBase64String(Resonite.Assets.Textures.PngFormat.Write(
        new Resonite.Assets.Textures.PixelImage(1, 1, Resonite.Assets.Textures.PixelLayout.Rgba, 8, [red, 34, 56, 255])));

    /// <summary>negative_scale_node with its unplaced node in the scene, so every matrix and mirror is written.</summary>
    public static string PlacedNegativeScale() =>
        GltfFixtures.Variant("negative_scale_node", file => file["scenes"]![0]!["nodes"]!.AsArray().Add(2));

    public static string SkinnedTwice() => GltfFixtures.Variant("gltf/skinned", file =>
    {
        file["skins"]!.AsArray().Add(new JsonObject { ["joints"] = new JsonArray(2, 1, 0), ["inverseBindMatrices"] = file["skins"]![0]!["inverseBindMatrices"]!.DeepClone() });
        file["nodes"]!.AsArray().Add(new JsonObject { ["name"] = "Second Body", ["mesh"] = 0, ["skin"] = 1 });
        file["scenes"]![0]!["nodes"]!.AsArray().Add(4);
    });

    public static string SkinnedAndStatic() => GltfFixtures.Variant("gltf/skinned", file =>
    {
        file["nodes"]!.AsArray().Add(new JsonObject { ["name"] = "Static Body", ["mesh"] = 0, ["translation"] = new JsonArray(2, 0, 0) });
        file["scenes"]![0]!["nodes"]!.AsArray().Add(4);
    });

    // Two images, so a writer that keeps only the first one no material samples is caught.
    public static string WithUnusedImages(string fixture) => GltfFixtures.Variant(fixture, file =>
    {
        foreach (byte red in new byte[] { 12, 13 })
            file["images"]!.AsArray().Add(new JsonObject { ["uri"] = "data:image/png;base64," + OnePixelPng(red) });
    });
}
