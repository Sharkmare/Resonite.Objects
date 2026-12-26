using System.Globalization;
using System.Text.Json;
using Resonite.Assets.Conversion;
using Resonite.Assets.Gltf;
using static Resonite.Objects.Import.Gltf.RcodeLiterals;

namespace Resonite.Objects.Import.Gltf;

public static class GltfLightText
{
    public const string Extension = "KHR_lights_punctual";

    public const string PhotometricIntensity = "light-photometric-intensity";

    public const string IntensityClamped = "light-intensity-clamped";

    public const string RangeInfinite = "light-range-infinite";

    public const string RangeNodeScale = "light-range-node-scale";

    public const string SpotInnerCone = "spot-inner-cone";

    public static IReadOnlyList<string> LossNames { get; } = [IntensityClamped, PhotometricIntensity, RangeInfinite, RangeNodeScale, SpotInnerCone];

    // LightsManager clamps to this.
    private const float RendererIntensityLimit = 1024f;

    private const double UnitScaleTolerance = 1e-6;

    // Unity lights shine along +Z, glTF's along -Z.
    private const string FacingMinusZ = "floatQ(0, 1, 0, 0)";

    public static IReadOnlyDictionary<int, string> Lines(GltfFile file, GltfPackageOptions options, List<string> refusals, List<ConversionLoss> acceptedLosses)
    {
        var lines = new Dictionary<int, string>();
        var lights = DefinedLights(file);
        var ledger = new LossLedger(LossNames, options.LightLosses);
        var parents = Parents(file);
        float intensityScale = options.NormalizeLightIntensity ? NormalizingScale(lights) : 1f;
        for (int node = 0; node < file.Count("nodes"); node++)
        {
            JsonElement description = file.Item("nodes", node);
            if (!description.TryGetProperty("extensions", out JsonElement extensions) || !extensions.TryGetProperty(Extension, out JsonElement placement))
                continue;
            string nodeLabel = GltfPackageWriter.Label(description, "node", node);
            int index = placement.TryGetProperty("light", out JsonElement indexElement) ? indexElement.GetInt32() : -1;
            if (index < 0 || index >= lights.Count)
            {
                refusals.Add($"node {nodeLabel} places light {index.ToString(CultureInfo.InvariantCulture)}, which the file's {Extension} does not define");
                continue;
            }
            if (LightLine(lights[index], index, ScaledOnTheWay(file, parents, node), intensityScale, ledger, nodeLabel, refusals) is string line)
                lines[node] = line;
        }

        try
        {
            acceptedLosses.AddRange(ledger.RequireAllowed());
        }
        catch (LossRefusedException refused)
        {
            refusals.Add($"lights: {refused.Message} Accept them with their names in LightLosses.");
        }
        return lines;
    }

    public static float NormalizingScale(IReadOnlyList<JsonElement> lights)
    {
        float brightest = 0f;
        foreach (var (light, index) in lights.Select((light, index) => (light, index)))
            brightest = Math.Max(brightest, light.TryGetProperty("intensity", out JsonElement intensityElement)
                ? intensityElement.ReadSingle($"light {GltfPackageWriter.Label(light, "light", index)}: intensity") : 1f);
        return brightest > 1f ? 1f / brightest : 1f;
    }

    private static string? LightLine(JsonElement light, int index, bool scaled, float intensityScale, LossLedger ledger, string nodeLabel, List<string> refusals)
    {
        string label = GltfPackageWriter.Label(light, "light", index);
        string? type = light.TryGetProperty("type", out JsonElement typeElement) ? typeElement.GetString() : null;
        string? engineType = type switch { "directional" => "Directional", "point" => "Point", "spot" => "Spot", _ => null };
        if (engineType is null)
        {
            refusals.Add($"light {label} on node {nodeLabel} is of type {type ?? "(none)"}; KHR_lights_punctual defines directional, point and spot");
            return null;
        }

        float[] color = light.TryGetProperty("color", out JsonElement colorElement) ? [.. colorElement.EnumerateArray().Select(channel => channel.ReadSingle($"light {label}: color"))] : [1, 1, 1];
        float authored = light.TryGetProperty("intensity", out JsonElement intensityElement) ? intensityElement.ReadSingle($"light {label}: intensity") : 1f;
        float intensity = authored * intensityScale;
        if (intensity == 0 && authored != 0)
        {
            refusals.Add($"light {label}: intensity {Float(authored)} normalizes to 0 beside the brightest light; import without normalizing");
            return null;
        }
        if (color.Length != 3)
        {
            refusals.Add($"light {label} has a colour of {color.Length} channels; KHR_lights_punctual gives three");
            return null;
        }
        var members = new List<string> { $"LightType = {engineType}", $"Intensity = {Float(intensity)}", $"Color = {LinearColor(color[0], color[1], color[2], 1)}" };
        ledger.Add(PhotometricIntensity);
        if (Math.Abs(intensity) > RendererIntensityLimit)
            ledger.Add(IntensityClamped);

        if (type != "directional")
        {
            if (light.TryGetProperty("range", out JsonElement rangeElement))
            {
                float range = rangeElement.ReadSingle($"light {label}: range");
                if (!(range > 0))
                {
                    refusals.Add($"light {label} has range {Float(range)}; KHR_lights_punctual requires one above 0");
                    return null;
                }
                members.Add($"Range = {Float(range)}");
                if (scaled)
                    ledger.Add(RangeNodeScale);
            }
            else
                ledger.Add(RangeInfinite);
        }

        if (type == "spot")
        {
            JsonElement spot = light.TryGetProperty("spot", out JsonElement spotElement) ? spotElement : default;
            double inner = spot.ValueKind == JsonValueKind.Object && spot.TryGetProperty("innerConeAngle", out JsonElement innerElement) ? innerElement.GetDouble() : 0;
            double outer = spot.ValueKind == JsonValueKind.Object && spot.TryGetProperty("outerConeAngle", out JsonElement outerElement) ? outerElement.GetDouble() : Math.PI / 4;
            if (!(inner >= 0 && inner < outer && outer <= Math.PI / 2))
            {
                refusals.Add($"light {label} has cone angles {inner.ToString(CultureInfo.InvariantCulture)} and {outer.ToString(CultureInfo.InvariantCulture)}; KHR_lights_punctual requires 0 <= inner < outer <= pi/2");
                return null;
            }
            // SpotAngle is the whole cone, glTF's angle half of it.
            members.Add($"SpotAngle = {Float((float)(2 * outer * 180 / Math.PI))}");
            ledger.Add(SpotInnerCone);
        }
        return $"slot {String(label)} {{ Rotation = {FacingMinusZ}; Light {{ {string.Join("; ", members)} }} }}";
    }

    private static List<JsonElement> DefinedLights(GltfFile file) =>
        file.Root.TryGetProperty("extensions", out JsonElement extensions) && extensions.TryGetProperty(Extension, out JsonElement extension) && extension.TryGetProperty("lights", out JsonElement lights)
            ? [.. lights.EnumerateArray()]
            : [];

    private static Dictionary<int, int> Parents(GltfFile file)
    {
        var parents = new Dictionary<int, int>();
        for (int node = 0; node < file.Count("nodes"); node++)
            if (file.Item("nodes", node).TryGetProperty("children", out JsonElement children))
                foreach (JsonElement child in children.EnumerateArray())
                    parents.TryAdd(child.GetInt32(), node);
        return parents;
    }

    private static bool ScaledOnTheWay(GltfFile file, Dictionary<int, int> parents, int node)
    {
        var visited = new HashSet<int>();
        for (int current = node; visited.Add(current); current = parents.TryGetValue(current, out int parent) ? parent : current)
            if (Scales(file.Item("nodes", current)))
                return true;
        return false;
    }

    private static bool Scales(JsonElement node)
    {
        if (node.TryGetProperty("scale", out JsonElement scale))
            return scale.EnumerateArray().Any(axis => axis.GetDouble() != 1);
        if (!node.TryGetProperty("matrix", out JsonElement matrix))
            return false;
        double[] columnMajor = [.. matrix.EnumerateArray().Select(element => element.GetDouble())];
        for (int column = 0; column < 3; column++)
        {
            double length = Math.Sqrt(Enumerable.Range(0, 3).Sum(row => columnMajor[column * 4 + row] * columnMajor[column * 4 + row]));
            if (Math.Abs(length - 1) > UnitScaleTolerance)
                return true;
        }
        return false;
    }
}
