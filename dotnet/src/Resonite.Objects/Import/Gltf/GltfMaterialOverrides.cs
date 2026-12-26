using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Resonite.Code.Catalogs;
using static Resonite.Objects.Import.Gltf.RcodeLiterals;

namespace Resonite.Objects.Import.Gltf;

/// <summary>How a texture an override names is sampled, which decides the StaticTexture2D written for it.</summary>
public enum GltfTextureRole
{
    /// <summary>A colour image, at the engine's default profile.</summary>
    Color,
    /// <summary>A mask or other data, marked PreferredProfile Linear.</summary>
    Linear,
    /// <summary>A normal map, marked IsNormalMap.</summary>
    Normal,
    /// <summary>A metallic-roughness image repacked to metallic in red and smoothness in alpha.</summary>
    MetallicGloss,
    /// <summary>An occlusion image read from red, marked Linear.</summary>
    Occlusion,
    /// <summary>An occlusion image with red copied into green, as PBS_Metallic reads it.</summary>
    OcclusionInGreen,
}

/// <summary>One member value of an override: a literal of the member's type, or a glTF texture.</summary>
public abstract record GltfOverrideValue
{
    public sealed record Number(float Value) : GltfOverrideValue;
    public sealed record Integer(int Value) : GltfOverrideValue;
    public sealed record Flag(bool Value) : GltfOverrideValue;
    public sealed record EnumName(string Value) : GltfOverrideValue;
    public sealed record Vector2(float X, float Y) : GltfOverrideValue;
    /// <summary>A colour in linear space, as glTF factors are.</summary>
    public sealed record LinearColor(float R, float G, float B, float A) : GltfOverrideValue;
    public sealed record Texture(int Index, GltfTextureRole Role) : GltfOverrideValue;
}

/// <summary>A component beside the material that drives one of its fields.</summary>
public sealed record GltfOverrideDriver(string Type, string DriveMember, string TargetMember, IReadOnlyDictionary<string, GltfOverrideValue> Members);

/// <summary>The material component written for one glTF material in place of the one the writer would choose.</summary>
public sealed record GltfMaterialOverride(string Type, IReadOnlyDictionary<string, GltfOverrideValue> Members, IReadOnlyList<GltfOverrideDriver> Drivers);

/// <summary>A material override file that cannot be read, each problem naming the override and member.</summary>
public sealed class GltfMaterialOverrideException(IReadOnlyList<string> problems)
    : Exception("the material overrides cannot be read:\n" + string.Join("\n", problems))
{
    public IReadOnlyList<string> Problems { get; } = problems;
}

/// <summary>Material overrides read from a JSON file, each checked against the catalog.</summary>
public static partial class GltfMaterialOverrides
{
    public const string Format = "resonite-objects-material-overrides";
    public const int FormatVersion = 1;
    private const string MaterialInterface = "IAssetProvider<Material>";
    private const string TextureInterface = "IAssetProvider<ITexture2D>";

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex Identifier();

    public static IReadOnlyDictionary<int, GltfMaterialOverride> Read(string path) => Parse(File.ReadAllText(path));

    /// <summary>The override file layout, with values as the README's glTF import section gives them.</summary>
    public static IReadOnlyDictionary<int, GltfMaterialOverride> Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        if (Text(root, "format") != Format || !root.TryGetProperty("formatVersion", out JsonElement version) || version.GetInt32() != FormatVersion)
            throw new GltfMaterialOverrideException([$"a material override file starts with \"format\": \"{Format}\" and \"formatVersion\": {FormatVersion}"]);
        var overrides = new Dictionary<int, GltfMaterialOverride>();
        foreach (JsonProperty material in root.GetProperty("materials").EnumerateObject())
        {
            if (!int.TryParse(material.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int index))
                throw new GltfMaterialOverrideException([$"material override key {material.Name} is not a glTF material index"]);
            string where = $"material override {index}";
            string type = Text(material.Value, "type") ?? throw new GltfMaterialOverrideException([$"{where} names no type"]);
            var drivers = new List<GltfOverrideDriver>();
            if (material.Value.TryGetProperty("drivers", out JsonElement driverList))
                foreach (JsonElement driver in driverList.EnumerateArray())
                    drivers.Add(new GltfOverrideDriver(
                        Text(driver, "type") ?? throw new GltfMaterialOverrideException([$"{where}: a driver names no type"]),
                        Text(driver, "drive") ?? throw new GltfMaterialOverrideException([$"{where}: a driver names no drive member"]),
                        Text(driver, "target") ?? throw new GltfMaterialOverrideException([$"{where}: a driver names no target member"]),
                        Members(driver, $"{where} driver")));
            overrides[index] = new GltfMaterialOverride(type, Members(material.Value, where), drivers);
        }
        return overrides;
    }

    private static Dictionary<string, GltfOverrideValue> Members(JsonElement owner, string where)
    {
        var members = new Dictionary<string, GltfOverrideValue>(StringComparer.Ordinal);
        if (owner.TryGetProperty("members", out JsonElement list))
            foreach (JsonProperty member in list.EnumerateObject())
                members[member.Name] = Value(member.Value, $"{where} member {member.Name}");
        return members;
    }

    private static GltfOverrideValue Value(JsonElement value, string where)
    {
        float Finite(JsonElement number) => float.IsFinite(number.GetSingle()) ? number.GetSingle()
            : throw new GltfMaterialOverrideException([$"{where}: {number.GetRawText()} is past the range of a float"]);
        switch (value.ValueKind)
        {
            case JsonValueKind.Number:
                return new GltfOverrideValue.Number(Finite(value));
            case JsonValueKind.True or JsonValueKind.False:
                return new GltfOverrideValue.Flag(value.GetBoolean());
            case JsonValueKind.String:
                string name = value.GetString()!;
                return Identifier().IsMatch(name) ? new GltfOverrideValue.EnumName(name) : throw new GltfMaterialOverrideException([$"{where}: {name} is not an enum value name"]);
        }
        if (value.ValueKind != JsonValueKind.Object)
            throw new GltfMaterialOverrideException([$"{where}: a value is a number, true or false, an enum name, or an object with one of int, float2, color or texture"]);
        if (value.TryGetProperty("texture", out JsonElement texture))
        {
            string role = Text(value, "as") ?? "color";
            GltfTextureRole parsed = role switch
            {
                "color" => GltfTextureRole.Color,
                "linear" => GltfTextureRole.Linear,
                "normal" => GltfTextureRole.Normal,
                "metallic-gloss" => GltfTextureRole.MetallicGloss,
                "occlusion" => GltfTextureRole.Occlusion,
                "occlusion-green" => GltfTextureRole.OcclusionInGreen,
                _ => throw new GltfMaterialOverrideException([$"{where}: texture role {role} is none of color, linear, normal, metallic-gloss, occlusion, occlusion-green"]),
            };
            return new GltfOverrideValue.Texture(texture.GetInt32(), parsed);
        }
        if (value.TryGetProperty("int", out JsonElement integer))
            return new GltfOverrideValue.Integer(integer.GetInt32());
        float[] numbers(string key, int count)
        {
            float[] read = [.. value.GetProperty(key).EnumerateArray().Select(Finite)];
            return read.Length == count ? read : throw new GltfMaterialOverrideException([$"{where}: {key} takes {count} numbers"]);
        }
        if (value.TryGetProperty("float2", out _))
        {
            float[] pair = numbers("float2", 2);
            return new GltfOverrideValue.Vector2(pair[0], pair[1]);
        }
        if (value.TryGetProperty("color", out _))
        {
            float[] colour = numbers("color", 4);
            return new GltfOverrideValue.LinearColor(colour[0], colour[1], colour[2], colour[3]);
        }
        throw new GltfMaterialOverrideException([$"{where}: an object value holds one of int, float2, color or texture"]);
    }

    /// <summary>Every reason an override cannot be written as the catalog's engine holds it.</summary>
    public static List<string> Check(IReadOnlyDictionary<int, GltfMaterialOverride> overrides, Catalog catalog, int materialCount, int textureCount)
    {
        var reasons = new List<string>();
        foreach (var (index, material) in overrides.OrderBy(pair => pair.Key))
        {
            string where = $"material override {index}";
            if (index >= materialCount)
                reasons.Add($"{where}: the file has {materialCount} materials");
            if (!catalog.Components.TryGetValue(material.Type, out CatalogComponent? component) || !component.Implements.Contains(MaterialInterface))
            {
                reasons.Add($"{where}: {material.Type} is not a material component of the catalog");
                continue;
            }
            CheckMembers(component, material.Members, where, catalog, textureCount, reasons);
            foreach (GltfOverrideDriver driver in material.Drivers)
            {
                string driverWhere = $"{where} driver {driver.Type}";
                if (!catalog.Components.TryGetValue(driver.Type, out CatalogComponent? driverComponent))
                {
                    reasons.Add($"{driverWhere}: not a component of the catalog");
                    continue;
                }
                if (!driverComponent.Members.TryGetValue(driver.DriveMember, out CatalogMember? drive) || drive.Kind != MemberKind.Drive)
                    reasons.Add($"{driverWhere}: {driver.DriveMember} is not a drive member of {driver.Type}");
                else if (!component.Members.TryGetValue(driver.TargetMember, out CatalogMember? target) || target.Kind != MemberKind.Field || target.Type != drive.Type)
                    reasons.Add($"{driverWhere}: {material.Type} has no {drive.Type} field {driver.TargetMember} for {driver.DriveMember} to drive");
                if (material.Members.ContainsKey(driver.TargetMember))
                    reasons.Add($"{driverWhere}: {driver.TargetMember} is driven, so the override does not also set it");
                CheckMembers(driverComponent, driver.Members, driverWhere, catalog, textureCount, reasons);
            }
        }
        return reasons;
    }

    private static void CheckMembers(CatalogComponent component, IReadOnlyDictionary<string, GltfOverrideValue> members, string where, Catalog catalog, int textureCount, List<string> reasons)
    {
        foreach (var (name, value) in members)
        {
            if (!component.Members.TryGetValue(name, out CatalogMember? member))
            {
                reasons.Add($"{where}: {component.Name} has no member {name}");
                continue;
            }
            string? problem = (member.Kind, value) switch
            {
                (MemberKind.Reference, GltfOverrideValue.Texture texture) when member.Target == TextureInterface =>
                    texture.Index < 0 || texture.Index >= textureCount ? $"texture {texture.Index} is not one of the file's {textureCount}" : null,
                (MemberKind.Reference, _) => $"is a reference to {member.Target}; an override sets it to a texture",
                (MemberKind.Field, GltfOverrideValue.Number) when member.Type == "float" => null,
                (MemberKind.Field, GltfOverrideValue.Integer) when member.Type == "int" => null,
                (MemberKind.Field, GltfOverrideValue.Flag) when member.Type == "bool" => null,
                (MemberKind.Field, GltfOverrideValue.Vector2) when member.Type == "float2" => null,
                (MemberKind.Field, GltfOverrideValue.LinearColor) when member.Type == "colorX" => null,
                (MemberKind.Field, GltfOverrideValue.EnumName enumName) when catalog.Types.TryGetValue(member.Type!, out CatalogType? type) && type.Kind == TypeKind.Enum =>
                    type.Values.Contains(enumName.Value) ? null : $"{enumName.Value} is not a value of {member.Type} ({string.Join(", ", type.Values)})",
                _ => $"is a {member.Kind.ToString().ToLowerInvariant()} of {member.Type ?? member.Target}, which the value given does not fit",
            };
            if (problem is not null)
                reasons.Add($"{where} member {name}: {problem}");
        }
    }

    /// <summary>The material line, then a line per driver, with textures from the texture table.</summary>
    internal static string Write(GltfMaterialOverride material, string id, Func<TextureUse, string?> textureId)
    {
        var lines = new List<string> { Component(material.Type, id, material.Members, textureId) };
        foreach (GltfOverrideDriver driver in material.Drivers)
        {
            var members = new Dictionary<string, GltfOverrideValue>(driver.Members, StringComparer.Ordinal);
            string body = Body(members, textureId);
            string drive = $"{driver.DriveMember} = @{id}.{driver.TargetMember}";
            lines.Add($"{driver.Type} {{ {(body.Length == 0 ? drive : drive + "; " + body)} }}");
        }
        return string.Join("\n", lines);
    }

    private static string Component(string type, string id, IReadOnlyDictionary<string, GltfOverrideValue> members, Func<TextureUse, string?> textureId)
    {
        string body = Body(members, textureId);
        return body.Length == 0 ? $"{type} as {id}" : $"{type} as {id} {{ {body} }}";
    }

    private static string Body(IReadOnlyDictionary<string, GltfOverrideValue> members, Func<TextureUse, string?> textureId) =>
        string.Join("; ", members.Select(pair => $"{pair.Key} = {Literal(pair.Value, textureId)}"));

    private static string Literal(GltfOverrideValue value, Func<TextureUse, string?> textureId) => value switch
    {
        GltfOverrideValue.Number number => Float(number.Value),
        GltfOverrideValue.Integer integer => integer.Value.ToString(CultureInfo.InvariantCulture),
        GltfOverrideValue.Flag flag => flag.Value ? "true" : "false",
        GltfOverrideValue.EnumName name => name.Value,
        GltfOverrideValue.Vector2 vector => Float2(vector.X, vector.Y),
        GltfOverrideValue.LinearColor colour => RcodeLiterals.LinearColor(colour.R, colour.G, colour.B, colour.A),
        GltfOverrideValue.Texture texture => "@" + (textureId(Use(texture)) ?? throw new GltfMaterialOverrideException([$"texture {texture.Index} has no image the package can hold"])),
        _ => throw new InvalidOperationException(value.GetType().Name),
    };

    private static TextureUse Use(GltfOverrideValue.Texture texture) => texture.Role switch
    {
        GltfTextureRole.Normal => new TextureUse(texture.Index, NormalMap: true),
        GltfTextureRole.MetallicGloss => new TextureUse(texture.Index, NormalMap: false, Repack: new MetallicRepack(1, 1)),
        GltfTextureRole.Occlusion => new TextureUse(texture.Index, NormalMap: false, Occlusion: true),
        GltfTextureRole.OcclusionInGreen => new TextureUse(texture.Index, NormalMap: false, Occlusion: true, OcclusionToGreen: true),
        GltfTextureRole.Linear => new TextureUse(texture.Index, NormalMap: false, Linear: true),
        _ => new TextureUse(texture.Index, NormalMap: false),
    };

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
