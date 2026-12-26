using System.Text.Json;
using Resonite.Assets.Textures;
using static Resonite.Objects.Import.Gltf.RcodeLiterals;

namespace Resonite.Objects.Import.Gltf;

/// <summary>One StaticTexture2D per glTF texture and use, because a normal map is flagged.</summary>
internal readonly record struct TextureUse(int Texture, bool NormalMap, MetallicRepack? Repack = null, bool Occlusion = false, bool OcclusionToGreen = false, bool Linear = false);

/// <summary>The factors a metallic-roughness texture is repacked with.</summary>
internal readonly record struct MetallicRepack(float MetallicFactor, float RoughnessFactor)
{
    public bool Exact => MetallicFactor == 1 && RoughnessFactor == 1;
}

/// <summary>One glTF material as the Resonite Code of a material component holding what its author wrote.</summary>
internal sealed class GltfMaterialText
{
    private const string AlbedoSlot = "Albedo", EmissionSlot = "EmissionMap", NormalSlot = "NormalMap", OcclusionSlot = "OcclusionMap", MetallicSlot = "MetallicMap";

    /// <summary>A UV transform whose v offset becomes `1 - offset - scale`, as v runs flipped from glTF's.</summary>
    private readonly record struct MapTransform(float OffsetX, float OffsetY, float ScaleX, float ScaleY)
    {
        public static readonly MapTransform Identity = new(0, 0, 1, 1);
        public string Scale => Float2(ScaleX, ScaleY);
        public string Offset => Float2(OffsetX, 1 - OffsetY - ScaleY);
    }

    private sealed record MapRead(string Slot, string? Id, int UvSet, MapTransform Transform, int Texture, MetallicRepack? Repack = null);

    private readonly JsonElement? _material;
    private readonly string _label;
    private readonly GltfPackageOptions _options;
    private readonly Func<TextureUse, string?> _textureId;
    private readonly Func<int, bool> _hasImage;
    private readonly List<string> _refusals;
    private readonly List<string> _members = [];

    private GltfMaterialText(JsonElement? material, string label, GltfPackageOptions options, Func<TextureUse, string?> textureId, Func<int, bool> hasImage, List<string> refusals)
    {
        _material = material;
        _label = label;
        _options = options;
        _textureId = textureId;
        _hasImage = hasImage;
        _refusals = refusals;
    }

    /// <summary>The component line `Type as id { ... }`, glTF's default material when the file has none.</summary>
    public static string Write(JsonElement? material, string label, string id, GltfPackageOptions options, Func<TextureUse, string?> textureId, Func<int, bool> hasImage, List<string> refusals) =>
        new GltfMaterialText(material, label, options, textureId, hasImage, refusals).Write(id);

    private string Write(string id)
    {
        CheckExtensions();
        bool unlit = Has("extensions", "KHR_materials_unlit") && _options.Follows(GltfFindings.Unlit);
        bool doubleSided = Bool(_material, "doubleSided") && _options.Follows(GltfFindings.DoubleSided);
        string alphaMode = _options.Follows(GltfFindings.AlphaMode) ? Text(_material, "alphaMode") ?? "OPAQUE" : "OPAQUE";
        float alphaCutoff = Number(_material, "alphaCutoff") ?? 0.5f;
        JsonElement? pbr = Child(_material, "pbrMetallicRoughness");

        var maps = new List<MapRead>();
        AddMap(maps, AlbedoSlot, Child(pbr, "baseColorTexture"), normalMap: false);
        if (!unlit)
        {
            AddMap(maps, EmissionSlot, Child(_material, "emissiveTexture"), normalMap: false);
            AddMap(maps, NormalSlot, Child(_material, "normalTexture"), normalMap: true);
            AddMap(maps, OcclusionSlot, Child(_material, "occlusionTexture"), normalMap: false, follows: _options.Follows(GltfFindings.OcclusionTexture));
            AddMetallicMap(maps, pbr);
        }
        bool multiUv = maps.Any(map => map.UvSet != 0) || maps.Select(map => map.Transform).Distinct().Count() > 1;

        if (unlit)
            return Component("UnlitMaterial", id, () => WriteUnlit(pbr, maps, alphaMode, alphaCutoff, doubleSided));
        if (doubleSided && multiUv)
            Refuse(GltfFindings.DoubleSided, GltfFindings.TextureUvSet, "it is double-sided and samples its maps with different UV sets or transforms, and the engine has no dual-sided multi-UV material");
        if ((doubleSided || multiUv) && alphaMode == "BLEND")
            Refuse(GltfFindings.AlphaMode, doubleSided ? GltfFindings.DoubleSided : GltfFindings.TextureUvSet,
                $"it blends (alphaMode BLEND), and {(doubleSided ? "PBS_DualSidedMetallic" : "PBS_MultiUV_Metallic")} blends only as BlendMode Transparent (its IPBS_Material.BlendMode reads AlphaBlend back as Transparent), not as the Alpha blend PBS_Metallic gives BLEND");

        string type = doubleSided ? "PBS_DualSidedMetallic" : multiUv ? "PBS_MultiUV_Metallic" : "PBS_Metallic";
        ResolveOcclusionMap(maps, type);
        return Component(type, id, () => WriteLit(type, pbr, maps, alphaMode, alphaCutoff));
    }

    private string Component(string type, string id, Action writeMembers)
    {
        writeMembers();
        return _members.Count == 0 ? $"{type} as {id}" : $"{type} as {id} {{ {string.Join("; ", _members)} }}";
    }

    private void WriteLit(string type, JsonElement? pbr, List<MapRead> maps, string alphaMode, float alphaCutoff)
    {
        float[] baseColor = Numbers(pbr, "baseColorFactor") ?? [1, 1, 1, 1];
        Set("AlbedoColor", LinearColor(baseColor[0], baseColor[1], baseColor[2], baseColor[3]));
        // With a map, _METALLICGLOSSMAP reads metallic and smoothness from it and the shader ignores these.
        bool hasMap = maps.Any(map => map.Slot == MetallicSlot);
        // The import's map task waits on a texture nothing references, so OnAwake's 0 and 0.25 stay.
        bool engineDropsTexture = Child(pbr, "metallicRoughnessTexture") is not null && !_options.Follows(GltfFindings.MetallicRoughnessTexture);
        if (_options.Follows(GltfFindings.MetallicRoughnessFactors) && !hasMap && !engineDropsTexture)
        {
            float metallic = Number(pbr, "metallicFactor") ?? 1;
            // PBS_Metallic decodes _Metallic as sRGB, so it gets the encoding of glTF's linear value.
            Set("Metallic", Float(type == "PBS_Metallic" ? (float)MipChain.LinearToSrgb(metallic) : metallic));
            // Resonite's smoothness is one minus glTF's perceptual roughness, as in Unity's Standard shader.
            Set("Smoothness", Float(1 - (Number(pbr, "roughnessFactor") ?? 1)));
        }
        float[] emissive = Numbers(_material, "emissiveFactor") ?? [0, 0, 0];
        float strength = _options.Follows(GltfFindings.EmissiveStrength) ? Number(Child(Child(_material, "extensions"), "KHR_materials_emissive_strength"), "emissiveStrength") ?? 1 : 1;
        Set("EmissiveColor", LinearColor(emissive[0] * strength, emissive[1] * strength, emissive[2] * strength, 1));
        if (Child(_material, "normalTexture") is { } normal && Number(normal, "scale") is { } normalScale && _options.Follows(GltfFindings.NormalScale))
            Set("NormalScale", Float(normalScale));

        bool multiUv = type == "PBS_MultiUV_Metallic";
        foreach (var map in maps)
        {
            string member = map.Slot switch { AlbedoSlot => "AlbedoTexture", EmissionSlot => "EmissiveMap", _ => map.Slot };
            Set(member, "@" + map.Id);
            if (multiUv)
            {
                string prefix = map.Slot == "EmissionMap" ? "EmissionMap" : map.Slot;
                Set(prefix + "UV", map.UvSet.ToString(System.Globalization.CultureInfo.InvariantCulture));
                Set(prefix + "Scale", map.Transform.Scale);
                Set(prefix + "Offset", map.Transform.Offset);
            }
        }
        if (!multiUv && maps.Count > 0 && maps[0].Transform != MapTransform.Identity)
        {
            Set("TextureScale", maps[0].Transform.Scale);
            Set("TextureOffset", maps[0].Transform.Offset);
        }

        if (type == "PBS_Metallic")
            WriteBlendMode(alphaMode, alphaCutoff);
        else
        {
            Set("Culling", type == "PBS_DualSidedMetallic" ? "Off" : "Back");
            if (_options.Follows(GltfFindings.AlphaMode))
            {
                Set("AlphaHandling", alphaMode == "MASK" ? "AlphaClip" : "Opaque");
                if (alphaMode == "MASK")
                    Set("AlphaClip", Float(alphaCutoff));
            }
        }
    }

    private void WriteUnlit(JsonElement? pbr, List<MapRead> maps, string alphaMode, float alphaCutoff, bool doubleSided)
    {
        float[] baseColor = Numbers(pbr, "baseColorFactor") ?? [1, 1, 1, 1];
        Set("TintColor", LinearColor(baseColor[0], baseColor[1], baseColor[2], baseColor[3]));
        if (maps.FirstOrDefault(map => map.Slot == AlbedoSlot) is { } albedo)
        {
            if (albedo.UvSet != 0)
                Refuse(GltfFindings.Unlit, GltfFindings.TextureUvSet, $"it is unlit and samples its base colour with UV set {albedo.UvSet}, and UnlitMaterial samples only the first");
            Set("Texture", "@" + albedo.Id);
            if (albedo.Transform != MapTransform.Identity)
            {
                Set("TextureScale", albedo.Transform.Scale);
                Set("TextureOffset", albedo.Transform.Offset);
            }
        }
        WriteBlendMode(alphaMode, alphaCutoff);
        // Sidedness Front draws the front faces only, which is what glTF's single-sided material asks for.
        Set("Sidedness", doubleSided ? "Double" : "Front");
    }

    // glTF BLEND fades the whole shaded colour like BlendMode Alpha, where Transparent keeps the specular.
    private void WriteBlendMode(string alphaMode, float alphaCutoff)
    {
        if (!_options.Follows(GltfFindings.AlphaMode))
            return;
        Set("BlendMode", alphaMode switch { "MASK" => "Cutout", "BLEND" => "Alpha", _ => "Opaque" });
        if (alphaMode == "MASK")
            Set("AlphaCutoff", Float(alphaCutoff));
    }

    private void AddMap(List<MapRead> maps, string slot, JsonElement? info, bool normalMap, bool follows = true, MetallicRepack? repack = null)
    {
        if (info is not { } textureInfo || !follows)
            return;
        int texture = textureInfo.GetProperty("index").GetInt32();
        // An occlusion map's texture waits for the material type, which decides the channel it is read from.
        string? id = null;
        if (slot == OcclusionSlot ? !_hasImage(texture) : (id = _textureId(new TextureUse(texture, normalMap, repack))) is null)
            return;
        if (slot == OcclusionSlot && Number(textureInfo, "strength") is { } occlusionStrength && occlusionStrength != 1)
            Refuse(GltfFindings.OcclusionTexture, null, $"its occlusion strength is {Float(occlusionStrength)}, and the engine's materials have no occlusion strength");

        int uvSet = UvSet(Number(textureInfo, "texCoord") ?? 0, slot);
        var transform = MapTransform.Identity;
        if (Child(Child(textureInfo, "extensions"), "KHR_texture_transform") is { } transformInfo && _options.Follows(GltfFindings.TextureTransform))
        {
            if (Number(transformInfo, "rotation") is { } rotation && rotation != 0)
                Refuse(GltfFindings.TextureTransform, null, $"its {slot} transform rotates by {Float(rotation)} radians, and the engine's materials have no texture rotation");
            float[] offset = Numbers(transformInfo, "offset") ?? [0, 0];
            float[] scale = Numbers(transformInfo, "scale") ?? [1, 1];
            transform = new MapTransform(offset[0], offset[1], scale[0], scale[1]);
            if (Number(transformInfo, "texCoord") is { } transformUvSet)
                uvSet = UvSet(transformUvSet, slot);
        }
        if (!_options.Follows(GltfFindings.TextureUvSet))
            uvSet = 0;
        maps.Add(new MapRead(slot, id, uvSet, transform, texture, repack));
    }

    private int UvSet(float written, string slot)
    {
        if (written != MathF.Truncate(written) || written is < 0 or > int.MaxValue)
            _refusals.Add($"material {_label}: its {slot} texCoord {Float(written)} is not a UV set index");
        return (int)written;
    }

    // PBS_Metallic reads occlusion from green and the other types from red, where glTF keeps it.
    private void ResolveOcclusionMap(List<MapRead> maps, string type)
    {
        int index = maps.FindIndex(map => map.Slot == OcclusionSlot);
        if (index >= 0)
            maps[index] = maps[index] with { Id = _textureId(new TextureUse(maps[index].Texture, false, null, true, type == "PBS_Metallic")) };
    }

    // The factors go into the repacked map, since the engine's own import builds the map alone.
    private void AddMetallicMap(List<MapRead> maps, JsonElement? pbr)
    {
        if (!_options.Follows(GltfFindings.MetallicRoughnessTexture))
            return;
        bool factors = _options.Follows(GltfFindings.MetallicRoughnessFactors);
        var repack = new MetallicRepack(factors ? Number(pbr, "metallicFactor") ?? 1 : 1, factors ? Number(pbr, "roughnessFactor") ?? 1 : 1);
        AddMap(maps, MetallicSlot, Child(pbr, "metallicRoughnessTexture"), normalMap: false, repack: repack);
    }

    private void CheckExtensions()
    {
        if (Child(_material, "extensions") is not { ValueKind: JsonValueKind.Object } extensions || !_options.Follows(GltfFindings.MaterialExtension))
            return;
        var unknown = extensions.EnumerateObject().Select(extension => extension.Name)
            .Where(name => name is not ("KHR_materials_unlit" or "KHR_materials_emissive_strength")).ToList();
        if (unknown.Count > 0)
            Refuse(GltfFindings.MaterialExtension, null, $"it uses {string.Join(", ", unknown)}, which no engine material holds");
    }

    private void Refuse(string finding, string? alternative, string reason) =>
        _refusals.Add($"material {_label}: {reason}. Accept the loss with {finding}{(alternative is null ? "" : $" or {alternative}")} in LeaveAtEngineDefault.");

    private void Set(string member, string value) => _members.Add($"{member} = {value}");

    private bool Has(string property, string name) => Child(Child(_material, property), name) is not null;

    private static JsonElement? Child(JsonElement? element, string name) =>
        element is { ValueKind: JsonValueKind.Object } found && found.TryGetProperty(name, out var child) ? child : null;

    private static bool Bool(JsonElement? element, string name) => Child(element, name) is { ValueKind: JsonValueKind.True };

    private static string? Text(JsonElement? element, string name) => Child(element, name)?.GetString();

    private float? Number(JsonElement? element, string name) =>
        Child(element, name) is { ValueKind: JsonValueKind.Number } number ? number.ReadSingle($"material {_label}: {name}") : null;

    private float[]? Numbers(JsonElement? element, string name) =>
        Child(element, name) is { ValueKind: JsonValueKind.Array } list ? [.. list.EnumerateArray().Select(item => item.ReadSingle($"material {_label}: {name}"))] : null;
}
