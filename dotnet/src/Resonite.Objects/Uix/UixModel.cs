using System.Text.Json.Nodes;

namespace Resonite.Objects.Uix;

public sealed class UixSpecException(IReadOnlyList<string> problems, string? source = null)
    : Exception("the UI spec cannot be written:\n" + string.Join("\n", problems))
{
    public IReadOnlyList<string> Problems { get; } = problems;

    /// <summary>Where the spec came from, as the caller named it, or null when a writer found the problem.</summary>
    public string? SpecSource { get; } = source;
}

/// <summary>A UI read from a spec: the object's name, whether RadiantUI's style is set up, and the canvas.</summary>
public sealed record UixDocument(string Name, bool RadiantStyle, UixElement Root);

/// <summary>One element, labelled by its id or as UIXSpec labels it, the label naming it in every problem.</summary>
public sealed record UixElement(string Type, string? Id, string Label, JsonObject Props, JsonObject? Style, IReadOnlyList<UixElement> Children, JsonObject? Bind = null, JsonNode? Actions = null)
{
    public JsonNode? Prop(string key) => Props[key];

    public bool Has(string key) => Props.ContainsKey(key);

    public string Context(string key) => $"element '{Label}' props.{key}";
}
