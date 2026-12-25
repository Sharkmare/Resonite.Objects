using System.Text.Json.Nodes;

namespace Resonite.Objects.Tests;

internal static class GltfLightFixtures
{
    public static string WithLight(JsonObject light, Action<JsonObject>? changeNode = null, Action<JsonObject>? wrapInParent = null) =>
        GltfFixtures.Variant("clean_triangle", file =>
        {
            file["extensions"] = new JsonObject { ["KHR_lights_punctual"] = new JsonObject { ["lights"] = new JsonArray(light) } };
            file["extensionsUsed"] = new JsonArray("KHR_lights_punctual");
            var node = file["nodes"]![0]!.AsObject();
            node["extensions"] = new JsonObject { ["KHR_lights_punctual"] = new JsonObject { ["light"] = 0 } };
            changeNode?.Invoke(node);
            if (wrapInParent is null)
                return;
            var parent = new JsonObject { ["name"] = "Holder", ["children"] = new JsonArray(0) };
            wrapInParent(parent);
            file["nodes"]!.AsArray().Add(parent);
            file["scenes"]![0]!["nodes"] = new JsonArray(1);
        });
}
