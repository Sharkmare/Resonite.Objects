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

// Engine reflection kept out of the test class, which xUnit reflects over before the engine's resolvers run.
internal static class CatalogReads
{
    private static readonly Dictionary<string, string> MemberWrappers = new()
    {
        ["field"] = "Sync`1", ["reference"] = "AssetRef`1|SyncRef`1", ["list"] = "SyncFieldList`1", ["referenceList"] = "SyncAssetList`1|SyncRefList`1",
    };

    private static readonly Dictionary<string, Type> Primitives = new()
    {
        ["bool"] = typeof(bool), ["int"] = typeof(int), ["long"] = typeof(long), ["float"] = typeof(float), ["string"] = typeof(string),
        ["Uri"] = typeof(Uri), ["float2"] = typeof(Elements.Core.float2), ["float3"] = typeof(Elements.Core.float3),
        ["floatQ"] = typeof(Elements.Core.floatQ), ["colorX"] = typeof(Elements.Core.colorX),
    };

    public static IEnumerable<string> Differences(JsonObject catalog)
    {
        var types = catalog["types"]!.AsObject();
        foreach (var (name, entry) in types)
        {
            if ((string?)entry!["kind"] == "value")
            {
                if (!Primitives.ContainsKey(name))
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
            if (Resolve((string)entry!["encoded"]!) is not { } type)
            {
                yield return $"component {name}: {entry["encoded"]} is not an engine type";
                continue;
            }
            var worker = (FrooxEngine.Worker)RuntimeHelpers.GetUninitializedObject(type);
            if (worker.Version != ((int?)entry["version"] ?? 0))
                yield return $"component {name}: the engine's version is {worker.Version}";
            foreach (var (memberName, member) in entry["members"]!.AsObject())
            {
                FieldInfo? field = type.GetField(memberName, BindingFlags.Public | BindingFlags.Instance);
                string kind = (string)member!["kind"]!;
                if (field is null)
                    yield return $"{name}.{memberName}: no such member";
                else if (!field.FieldType.IsGenericType || !MemberWrappers[kind].Split('|').Contains(field.FieldType.GetGenericTypeDefinition().Name))
                    yield return $"{name}.{memberName}: the engine's member is a {field.FieldType.Name}, not a {kind}";
                else if (member["type"] is { } valueType && ValueType((string)valueType!, types) is var expected && field.FieldType.GetGenericArguments()[0] != expected)
                    yield return $"{name}.{memberName}: the engine's value type is {field.FieldType.GetGenericArguments()[0]}, not {valueType}";
            }
        }
    }

    private static Type? ValueType(string name, JsonObject types)
    {
        bool nullable = name.EndsWith('?');
        string bare = name.TrimEnd('?');
        Type? type = Primitives.TryGetValue(bare, out Type? primitive) ? primitive : Resolve((string)types[bare]!["encoded"]!);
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
