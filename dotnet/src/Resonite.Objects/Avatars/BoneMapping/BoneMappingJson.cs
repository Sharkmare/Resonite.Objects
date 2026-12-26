using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Resonite.Objects.Avatars.BoneMapping;

/// <summary>The JSON forms of a skeleton and a mapping, as the README's map-bones section describes them.</summary>
public static class BoneMappingJson
{
    public static Skeleton ReadSkeleton(string json)
    {
        JsonNode root = JsonNode.Parse(json) ?? throw new FormatException("the skeleton file is empty");
        string name = root["name"]?.GetValue<string>() ?? "skeleton";
        string handedness = root["handedness"]?.GetValue<string>() ?? "left";
        Handedness hand = handedness.ToLowerInvariant() switch
        {
            "left" => Handedness.Left,
            "right" => Handedness.Right,
            _ => throw new FormatException($"handedness is '{handedness}', expected left or right"),
        };
        JsonArray nodes = root["nodes"]?.AsArray() ?? throw new FormatException("the skeleton has no nodes array");
        var list = new List<SkeletonNode>(nodes.Count);
        foreach (JsonNode? node in nodes)
        {
            if (node is null)
                throw new FormatException($"node {list.Count} is null");
            string nodeName = node["name"]?.GetValue<string>() ?? "";
            string where = $"node {list.Count} ({nodeName})";
            list.Add(new SkeletonNode(
                nodeName,
                node["parent"]?.GetValue<int>() ?? -1,
                Vector(node["position"], 3, 0, $"{where} position"),
                Rotation(node["rotation"], $"{where} rotation"),
                Vector(node["scale"], 3, 1, $"{where} scale")));
        }
        return new Skeleton(name, list, hand);
    }

    /// <summary>Reads {"ThighToShin": {"centre": 0.9, "spread": 0.3}, ...}, a name left out keeping its default.</summary>
    public static BodyProportions ReadProportions(string json)
    {
        JsonObject root = JsonNode.Parse(json)?.AsObject() ?? throw new FormatException("the proportions file is empty");
        var known = new HashSet<string>(ProportionNames.Concat(BoundNames));
        foreach (string key in root.Select(entry => entry.Key))
            if (!known.Contains(key))
                throw new FormatException($"unknown proportion {key}; known: {string.Join(", ", known)}");
        Proportion Read(string name, Proportion fallback) => root[name] is JsonObject entry
            ? new Proportion(Number(entry, "centre"), Number(entry, "spread"))
            : fallback;
        double Bound(string name, double fallback) => root[name] is JsonNode value ? value.GetValue<double>() : fallback;
        BodyProportions defaults = BodyProportions.Default;
        var proportions = new BodyProportions
        {
            ThighToShin = Read(nameof(BodyProportions.ThighToShin), defaults.ThighToShin),
            LegToHeight = Read(nameof(BodyProportions.LegToHeight), defaults.LegToHeight),
            AnkleHeightLow = Bound(nameof(BodyProportions.AnkleHeightLow), defaults.AnkleHeightLow),
            AnkleHeightHigh = Bound(nameof(BodyProportions.AnkleHeightHigh), defaults.AnkleHeightHigh),
            UpperArmToForearm = Read(nameof(BodyProportions.UpperArmToForearm), defaults.UpperArmToForearm),
            ArmToLeg = Read(nameof(BodyProportions.ArmToLeg), defaults.ArmToLeg),
            ShoulderOut = Read(nameof(BodyProportions.ShoulderOut), defaults.ShoulderOut),
            HeadFraction = Read(nameof(BodyProportions.HeadFraction), defaults.HeadFraction),
            EyeApart = Read(nameof(BodyProportions.EyeApart), defaults.EyeApart),
        };
        if (proportions.AnkleHeightLow <= 0 || proportions.AnkleHeightHigh <= proportions.AnkleHeightLow)
            throw new FormatException("AnkleHeightLow must be above 0 and below AnkleHeightHigh");
        return proportions;
    }

    private static readonly string[] ProportionNames =
    {
        nameof(BodyProportions.ThighToShin), nameof(BodyProportions.LegToHeight), nameof(BodyProportions.UpperArmToForearm),
        nameof(BodyProportions.ArmToLeg), nameof(BodyProportions.ShoulderOut), nameof(BodyProportions.HeadFraction), nameof(BodyProportions.EyeApart),
    };

    private static readonly string[] BoundNames = { nameof(BodyProportions.AnkleHeightLow), nameof(BodyProportions.AnkleHeightHigh) };

    private static double Number(JsonObject entry, string key)
    {
        double value = entry[key]?.GetValue<double>() ?? throw new FormatException($"a proportion needs {key}: {entry.ToJsonString()}");
        if (value <= 0)
            throw new FormatException($"{key} must be above 0: {entry.ToJsonString()}");
        return value;
    }

    public static string WriteSkeleton(Skeleton skeleton)
    {
        var nodes = new JsonArray();
        foreach (SkeletonNode node in skeleton.Nodes)
            nodes.Add(new JsonObject
            {
                ["name"] = node.Name,
                ["parent"] = node.Parent,
                ["position"] = new JsonArray(node.Position.X, node.Position.Y, node.Position.Z),
                ["rotation"] = new JsonArray(node.Rotation.X, node.Rotation.Y, node.Rotation.Z, node.Rotation.W),
                ["scale"] = new JsonArray(node.Scale.X, node.Scale.Y, node.Scale.Z),
            });
        var root = new JsonObject
        {
            ["name"] = skeleton.Name,
            ["handedness"] = skeleton.Handedness == Handedness.Right ? "right" : "left",
            ["nodes"] = nodes,
        };
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    public static string WriteMapping(BipedMapping mapping)
    {
        var bones = new JsonObject();
        foreach (MappedBone bone in mapping.Bones.Values.OrderBy(bone => bone.Bone))
            bones[bone.Bone.ToString()] = new JsonObject
            {
                ["node"] = bone.Node,
                ["name"] = bone.NodeName,
                ["confidence"] = Math.Round(bone.Confidence, 3),
                ["evidence"] = new JsonArray(bone.Evidence.Select(line => (JsonNode)JsonValue.Create(line)).ToArray()),
            };
        var root = new JsonObject
        {
            ["skeleton"] = mapping.SkeletonName,
            ["biped"] = mapping.IsBiped,
            ["bones"] = bones,
            ["notes"] = new JsonArray(mapping.Notes.Select(line => (JsonNode)JsonValue.Create(line)).ToArray()),
        };
        if (mapping.Frame is { } frame)
            root["frame"] = new JsonObject
            {
                ["up"] = Array(frame.Up),
                ["forward"] = Array(frame.Forward),
                ["right"] = Array(frame.Right),
                ["height"] = Math.Round(frame.Height, 5),
                ["evidence"] = new JsonArray(frame.Evidence.Select(line => (JsonNode)JsonValue.Create(line)).ToArray()),
            };
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    private static JsonArray Array(Vector3 value) => new(Round(value.X), Round(value.Y), Round(value.Z));

    private static JsonNode Round(float value) => JsonValue.Create(Math.Round(value, 5));

    private static Vector3 Vector(JsonNode? node, int count, float fallback, string where)
    {
        if (node is null)
            return new Vector3(fallback);
        float[] values = Floats(node, count, where);
        return new Vector3(values[0], values[1], values[2]);
    }

    private static Quaternion Rotation(JsonNode? node, string where)
    {
        if (node is null)
            return Quaternion.Identity;
        float[] values = Floats(node, 4, where);
        return new Quaternion(values[0], values[1], values[2], values[3]);
    }

    private static float[] Floats(JsonNode node, int count, string where)
    {
        JsonArray array = node.AsArray();
        if (array.Count != count)
            throw new FormatException($"expected {count} numbers, found {array.Count}: {node.ToJsonString()}");
        return array.Select(item =>
        {
            if (item is null)
                throw new FormatException($"{where}: a number is null");
            double number = item.GetValue<double>();
            float narrowed = (float)number;
            return float.IsFinite(narrowed) && (narrowed != 0 || number == 0) ? narrowed
                : throw new FormatException($"{where}: {item.ToJsonString()} does not fit a float");
        }).ToArray();
    }

}
