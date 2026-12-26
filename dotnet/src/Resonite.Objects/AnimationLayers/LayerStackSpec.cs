using System.Text.Json;
using System.Text.Json.Nodes;
using Resonite.Assets.Animations;
using Resonite.Assets.Values;

namespace Resonite.Objects.AnimationLayers;

/// <summary>Reads a layer stack from JSON, clip paths relative to the spec (docs/animation-layers.md).</summary>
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

    private static RigBone Bone(JsonObject node)
    {
        string name = Required<JsonValue>(node, "name").GetValue<string>();
        return new RigBone(name, node["parent"]?.GetValue<string>(),
            node["position"] is JsonArray position ? Vector(position, name, "position") : RigBone.Zero,
            node["rotation"] is JsonArray rotation ? Quaternion(rotation, name) : RigBone.Identity,
            node["scale"] is JsonArray scale ? Vector(scale, name, "scale") : RigBone.One);
    }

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
        var mask = node["mask"] is JsonObject maskNode
            ? maskNode.ToDictionary(entry => entry.Key, entry => Number(entry.Value!, $"layer {name}: mask weight for {entry.Key}"))
            : null;
        return new AnimationLayer(name, mode, clip(Required<JsonValue>(node, "clip").GetValue<string>()),
            node["weight"] is { } weight ? Number(weight, $"layer {name}: weight") : 1f, mask);
    }

    private static float Number(JsonNode node, string what)
    {
        float narrowed = node.GetValue<float>();
        return float.IsFinite(narrowed) && (narrowed != 0 || node.GetValue<double>() == 0) ? narrowed : throw Problem($"{what} {node.ToJsonString()} does not fit a float");
    }

    private static Float3 Vector(JsonArray values, string bone, string member)
    {
        float Part(int index) => Number(values[index]!, $"bone {bone}: {member}");
        return values.Count == 3 ? new Float3(Part(0), Part(1), Part(2)) : throw Problem($"bone {bone}: its {member} is three numbers");
    }

    private static FloatQ Quaternion(JsonArray values, string bone)
    {
        float Part(int index) => Number(values[index]!, $"bone {bone}: rotation");
        return values.Count == 4 ? new FloatQ(Part(0), Part(1), Part(2), Part(3)) : throw Problem($"bone {bone}: its rotation is four numbers, x y z w");
    }

    private static T Required<T>(JsonObject node, string key) where T : JsonNode =>
        node[key] as T ?? throw Problem($"\"{key}\" is missing or of the wrong kind");

    private static LayerStackException Problem(string message) => new([message]);
}
