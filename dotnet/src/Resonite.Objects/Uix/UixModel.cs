using System.Text.Json.Nodes;

namespace Resonite.Objects.Uix;

public sealed class UixSpecException(IReadOnlyList<string> problems)
    : Exception("the UI spec cannot be written:\n" + string.Join("\n", problems))
{
    public IReadOnlyList<string> Problems { get; } = problems;
}

/// <summary>A UI read from a spec: the object's name, whether RadiantUI's default style is set up, and the canvas.</summary>
public sealed record UixDocument(string Name, bool RadiantStyle, UixElement Root);

/// <summary>One element; Label is its id, or its type and build-order index as UIXSpec labels it, and names it in every problem.</summary>
public sealed record UixElement(string Type, string? Id, string Label, JsonObject Props, JsonObject? Style, IReadOnlyList<UixElement> Children, JsonObject? Bind = null)
{
    public JsonNode? Prop(string key) => Props[key];

    public bool Has(string key) => Props.ContainsKey(key);

    public string Context(string key) => $"element '{Label}' props.{key}";
}
