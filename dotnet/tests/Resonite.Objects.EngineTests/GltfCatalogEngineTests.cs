#if ENGINE
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Resonite.Objects.Tests;

namespace Resonite.Objects.EngineTests;

// The hand-written glTF package catalog held to the installed engine: every component type, every member's name and
// kind, every field's value type, every enum's values and every type version, read from the engine's own types.
public class GltfCatalogEngineTests
{
    private static readonly JsonObject Catalog = JsonNode.Parse(File.ReadAllText(GltfFixtures.Catalog))!.AsObject();

    [Fact]
    public void Every_component_member_and_enum_is_the_engines() => Assert.Equal(Array.Empty<string>(), CatalogReads.Differences(Catalog).ToArray());
}

// The animation layer catalog held to the installed engine the same way.
public class AnimationCatalogEngineTests
{
    private static readonly JsonObject Catalog = JsonNode.Parse(File.ReadAllText(LayerFixtures.Catalog))!.AsObject();

    [Fact]
    public void Every_component_member_and_enum_is_the_engines() => Assert.Equal(Array.Empty<string>(), CatalogReads.Differences(Catalog).ToArray());

    [Fact]
    public void A_member_the_engine_does_not_have_is_reported()
    {
        var broken = JsonNode.Parse(Catalog.ToJsonString())!.AsObject();
        broken["components"]!["LinearRotationMapper"]!["members"]!.AsObject().Add("_scaleDrive", new JsonObject { ["kind"] = "drive", ["type"] = "float3" });
        broken["components"]!["LinearMapper3D"]!["members"]!["TargetMax"]!["type"] = "floatQ";
        broken["components"]!["DynamicValueVariable<T>"]!["members"]!["Value"]!["type"] = "float3";   // a generic member held through its parameter
        var differences = CatalogReads.Differences(broken).ToArray();
        Assert.Contains("LinearRotationMapper._scaleDrive: no such member", differences);
        Assert.Contains(differences, difference => difference.StartsWith("LinearMapper3D.TargetMax: the engine's value type", StringComparison.Ordinal));
        Assert.Contains(differences, difference => difference.StartsWith("DynamicValueVariable<T>.Value: the engine's value type", StringComparison.Ordinal));
    }
}

// Engine reflection kept out of the test class, which xUnit reflects over before the engine's resolvers run.
internal static class CatalogReads
{
    private static readonly Dictionary<string, string> MemberWrappers = new()
    {
        ["field"] = "Sync`1", ["reference"] = "AssetRef`1|SyncRef`1|RelayRef`1", ["drive"] = "FieldDrive`1", ["list"] = "SyncFieldList`1",
        // Animator.Fields is a SyncList<DriveRef<IField>>, saved as a list of references like a SyncRefList
        ["referenceList"] = "SyncAssetList`1|SyncRefList`1|SyncList`1",
        ["array"] = "SyncArray`1|SyncLinear`1", ["computed"] = "RawOutput`1",
    };

    // Member kinds whose value type the catalog leaves unnamed or names in a form only its reader knows.
    private static readonly HashSet<string> WrapperOnlyKinds = ["struct", "array"];

    private static readonly HashSet<string> SingleValueWrappers =
        [.. new[] { "field", "reference", "drive" }.SelectMany(kind => MemberWrappers[kind].Split('|'))];

    // A generic component is checked closed over this argument, which stands for its parameter in member types.
    private static readonly Type GenericArgument = typeof(float);
    private const string GenericArgumentName = "float";

    private static readonly Dictionary<string, Type> Primitives = new()
    {
        ["bool"] = typeof(bool), ["int"] = typeof(int), ["long"] = typeof(long), ["float"] = typeof(float), ["string"] = typeof(string),
        ["Uri"] = typeof(Uri), ["float2"] = typeof(Elements.Core.float2), ["float3"] = typeof(Elements.Core.float3),
        ["floatQ"] = typeof(Elements.Core.floatQ), ["colorX"] = typeof(Elements.Core.colorX),
    };

    // any other value type is the Elements.Core type of that name (SphericalHarmonicsL1<colorX> too)
    private static Type? Primitive(string name)
    {
        if (Primitives.TryGetValue(name, out Type? known))
            return known;
        int open = name.IndexOf('<');
        if (open < 0)
            return typeof(Elements.Core.float3).Assembly.GetType("Elements.Core." + name);
        var arguments = name[(open + 1)..^1].Split(',').Select(argument => Primitive(argument.Trim())).ToArray();
        var definition = typeof(Elements.Core.float3).Assembly.GetType($"Elements.Core.{name[..open]}`{arguments.Length}");
        return definition is null || arguments.Any(argument => argument is null) ? null : definition.MakeGenericType(arguments!);
    }

    public static IEnumerable<string> Differences(JsonObject catalog)
    {
        var types = catalog["types"]!.AsObject();
        foreach (var (name, entry) in types)
        {
            if ((string?)entry!["kind"] == "value")
            {
                if (Primitive(name) is null)
                    yield return $"type {name}: no engine type to hold it to";
                continue;
            }
            if (Resolve((string)entry["encoded"]!) is not { } type)
            {
                yield return $"type {name}: {entry["encoded"]} is not an engine type";
                continue;
            }
            if ((string?)entry["kind"] == "enum" && !Enum.GetNames(type).SequenceEqual(entry["values"]!.AsArray().Select(value => (string)value!)))
                yield return $"enum {name}: the engine's values are {string.Join(", ", Enum.GetNames(type))}";
        }

        foreach (var (name, entry) in catalog["components"]!.AsObject())
        {
            var parameters = entry!["typeParameters"]?.AsArray().Select(parameter => (string)parameter!).ToArray() ?? [];
            string encoded = (string)entry["encoded"]! + (parameters.Length > 0 ? $"`{parameters.Length}" : "");
            if (Resolve(encoded) is not { } open)
            {
                yield return $"component {name}: {entry["encoded"]} is not an engine type";
                continue;
            }
            Type type = parameters.Length > 0 ? open.MakeGenericType(parameters.Select(_ => GenericArgument).ToArray()) : open;
            var worker = (FrooxEngine.Worker)RuntimeHelpers.GetUninitializedObject(type);
            if (worker.Version != ((int?)entry["version"] ?? 0))
                yield return $"component {name}: the engine's version is {worker.Version}";
            foreach (var (memberName, member) in entry["members"]!.AsObject())
            {
                // a member the engine keeps protected is saved like a public one
                FieldInfo? field = type.GetField(memberName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                string kind = (string)member!["kind"]!;
                if (field is null)
                    yield return $"{name}.{memberName}: no such member";
                else if (kind == "struct")
                {
                    // a structure is its own sync member (RootSpace, SyncList<ColorEntry>), not a value or reference
                    if (!typeof(FrooxEngine.ISyncMember).IsAssignableFrom(field.FieldType) || SingleValueWrappers.Contains(field.FieldType.IsGenericType ? field.FieldType.GetGenericTypeDefinition().Name : field.FieldType.Name))
                        yield return $"{name}.{memberName}: the engine's member is a {field.FieldType.Name}, not a structure";
                }
                else if (!field.FieldType.IsGenericType || !MemberWrappers[kind].Split('|').Contains(field.FieldType.GetGenericTypeDefinition().Name))
                    yield return $"{name}.{memberName}: the engine's member is a {field.FieldType.Name}, not a {kind}";
                else if (!WrapperOnlyKinds.Contains(kind) && member["type"] is { } valueType
                    && ValueType(parameters.Contains((string)valueType!) ? GenericArgumentName : (string)valueType!, types) is var expected
                    && field.FieldType.GetGenericArguments()[0] != expected)
                    yield return $"{name}.{memberName}: the engine's value type is {field.FieldType.GetGenericArguments()[0]}, not {valueType}";
            }
        }
    }

    private static Type? ValueType(string name, JsonObject types)
    {
        bool nullable = name.EndsWith('?');
        string bare = name.TrimEnd('?');
        Type? type = types[bare] is { } entry && (string?)entry["kind"] != "value" ? Resolve((string)entry["encoded"]!) : Primitive(bare);
        return nullable && type is not null ? typeof(Nullable<>).MakeGenericType(type) : type;
    }

    // "[Assembly]Namespace.Type", as TypeManager.EncodeType writes a type
    private static Type? Resolve(string encoded)
    {
        int close = encoded.IndexOf(']');
        string assembly = encoded[1..close], typeName = encoded[(close + 1)..];
        return AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(loaded => loaded.GetName().Name == assembly)?.GetType(typeName)
            ?? Assembly.Load(assembly).GetType(typeName);
    }
}
#endif
