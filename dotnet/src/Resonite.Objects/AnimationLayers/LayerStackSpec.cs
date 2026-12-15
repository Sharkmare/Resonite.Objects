using System.Text.Json;
using System.Text.Json.Nodes;
using Resonite.Assets.Animations;
using Resonite.Assets.Values;

namespace Resonite.Objects.AnimationLayers;

/// <summary>
/// Reads a layer stack from JSON. Clip paths are AnimX files relative to the spec file.
/// <code>
/// {
///   "name": "Layered Arm", "space": "Arm",
///   "bones": [ { "name": "Shoulder", "parent": null, "position": [0, 1, 0], "rotation": [0, 0, 0, 1], "scale": [1, 1, 1] } ],
///   "base": "clips/base.animx",
///   "layers": [ { "name": "Reach", "blend": "override", "clip": "clips/reach.animx", "weight": 1, "mask": { "Shoulder": 1, "Elbow.Rotation": 0.5 } } ]
/// }
/// </code>
/// A bone's position, rotation and scale default to zero, identity and one; "base", a layer's "weight" (1) and "mask"
/// (every channel of the clip) may be left out.
/// </summary>
public static class LayerStackSpec
{
    public static LayerStack Read(string path)
    {
        string directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        JsonObject root = JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? throw Problem($"{path} is not a JSON object");
        var clips = new Dictionary<string, Animation>(StringComparer.Ordinal);
        Animation Clip(string relative)
        {
            string full = Path.GetFullPath(Path.Combine(directory, relative));
            if (!clips.TryGetValue(full, out var clip))
                clips[full] = clip = AnimXFormat.Read(full);
            return clip;
        }

        var bones = Required<JsonArray>(root, "bones").Select((node, index) => Bone(node as JsonObject ?? throw Problem($"bone {index} is not an object"))).ToList();
        var layers = (root["layers"] as JsonArray ?? []).Select((node, index) => Layer(node as JsonObject ?? throw Problem($"layer {index} is not an object"), Clip)).ToList();
        string? baseClip = root["base"]?.GetValue<string>();
        return new LayerStack(Required<JsonValue>(root, "name").GetValue<string>(), Required<JsonValue>(root, "space").GetValue<string>(), bones,
            baseClip is null ? null : Clip(baseClip), layers);
    }

    private static RigBone Bone(JsonObject node) => new(
        Required<JsonValue>(node, "name").GetValue<string>(),
        node["parent"]?.GetValue<string>(),
        node["position"] is JsonArray position ? Vector(position, "position") : RigBone.Zero,
        node["rotation"] is JsonArray rotation ? Quaternion(rotation) : RigBone.Identity,
        node["scale"] is JsonArray scale ? Vector(scale, "scale") : RigBone.One);

    private static AnimationLayer Layer(JsonObject node, Func<string, Animation> clip)
    {
        string name = Required<JsonValue>(node, "name").GetValue<string>();
        string blend = Required<JsonValue>(node, "blend").GetValue<string>();
        var mode = blend switch
        {
            "override" => LayerBlend.Override,
            "additive" => throw Problem($"layer {name}: additive layers are planned and not written yet; blend is override"),
            _ => throw Problem($"layer {name}: blend is override, not {blend}"),
        };
        var mask = node["mask"] is JsonObject maskNode ? maskNode.ToDictionary(entry => entry.Key, entry => entry.Value!.GetValue<float>()) : null;
        return new AnimationLayer(name, mode, clip(Required<JsonValue>(node, "clip").GetValue<string>()), node["weight"]?.GetValue<float>() ?? 1f, mask);
    }

    private static Float3 Vector(JsonArray values, string what) => values.Count == 3
        ? new Float3(values[0]!.GetValue<float>(), values[1]!.GetValue<float>(), values[2]!.GetValue<float>())
        : throw Problem($"a bone's {what} is three numbers");

    private static FloatQ Quaternion(JsonArray values) => values.Count == 4
        ? new FloatQ(values[0]!.GetValue<float>(), values[1]!.GetValue<float>(), values[2]!.GetValue<float>(), values[3]!.GetValue<float>())
        : throw Problem("a bone's rotation is four numbers, x y z w");

    private static T Required<T>(JsonObject node, string key) where T : JsonNode =>
        node[key] as T ?? throw Problem($"\"{key}\" is missing or of the wrong kind");

    private static LayerStackException Problem(string message) => new([message]);
}
