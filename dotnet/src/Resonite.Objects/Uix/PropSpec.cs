using static Resonite.Objects.Uix.UixWriter;

namespace Resonite.Objects.Uix;

public enum PropKind
{
    String, Boolean, Number, Integer, Float2, Color, Padding, Alignment, Choice, Url, Sprite, List, Value, Object,
}

// A null default means the writer leaves the engine's value or derives it from another prop.
public sealed record PropSpec(string Name, PropKind Kind, object? Default = null);

public static class PropSpecs
{
    private static readonly float[] NoPadding = [0f, 0f, 0f, 0f];
    private static readonly float[] Origin = [0f, 0f];

    public static readonly PropSpec[] Common =
    [
        new("name", PropKind.String), new("active", PropKind.Boolean), new("anchorMin", PropKind.Float2), new("anchorMax", PropKind.Float2),
        new("offsetMin", PropKind.Float2), new("offsetMax", PropKind.Float2), new("pivot", PropKind.Float2), new("ignoreLayout", PropKind.Boolean, false),
        new("fitContent", PropKind.Choice),
    ];

    public static readonly PropSpec[] Repeat =
        [new("count", PropKind.Integer), new("start", PropKind.Integer, 0), new("var", PropKind.String, "i")];

    private static readonly PropSpec[] Stack =
    [
        new("spacing", PropKind.Number, 0f), new("padding", PropKind.Padding, NoPadding), new("childAlignment", PropKind.Alignment),
        new("forceExpandWidth", PropKind.Boolean), new("forceExpandHeight", PropKind.Boolean),
    ];

    public static readonly IReadOnlyDictionary<string, PropSpec[]> ByType = new Dictionary<string, PropSpec[]>(StringComparer.Ordinal)
    {
        ["canvas"] =
        [
            new("size", PropKind.Float2, new[] { DefaultCanvasWidth, DefaultCanvasHeight }), new("scale", PropKind.Number, DefaultCanvasScale),
            new("grabbable", PropKind.Boolean, false), new("collider", PropKind.Boolean), new("billboard", PropKind.Boolean, false),
            new("title", PropKind.String), new("titleHeight", PropKind.Number, DefaultTitleHeight), new("backstop", PropKind.Value),
            new("fallbackFonts", PropKind.Boolean, true),
        ],
        ["panel"] = [new("color", PropKind.Color, "background"), new("sprite", PropKind.Sprite), new("nineSlice", PropKind.Choice, "FixedSize")],
        ["vstack"] = Stack,
        ["hstack"] = Stack,
        ["grid"] = [new("cellSize", PropKind.Float2, new[] { 64f, 64f }), new("spacing", PropKind.Float2, Origin), new("childAlignment", PropKind.Alignment, "MiddleCenter")],
        ["scroll"] = [new("alignment", PropKind.Alignment), new("lockIn", PropKind.Boolean, true), new("fit", PropKind.Choice, "vertical")],
        ["overlay"] = [new("padding", PropKind.Padding, NoPadding), new("childAlignment", PropKind.Alignment)],
        ["spacer"] = [new("size", PropKind.Number, DefaultSpacerSize)],
        ["text"] =
        [
            new("content", PropKind.String, ""), new("fontSize", PropKind.Number), new("align", PropKind.Alignment), new("color", PropKind.Color),
            new("richText", PropKind.Boolean), new("autoSize", PropKind.Boolean), new("nullContent", PropKind.String), new("font", PropKind.Url),
        ],
        ["image"] =
        [
            new("color", PropKind.Color, "white"), new("url", PropKind.Url), new("preserveAspect", PropKind.Boolean), new("sprite", PropKind.Sprite),
            new("nineSlice", PropKind.Choice, "FixedSize"), new("interactionTarget", PropKind.Boolean), new("flipHorizontal", PropKind.Boolean),
            new("flipVertical", PropKind.Boolean),
        ],
        ["rawImage"] =
        [
            new("color", PropKind.Color, "white"), new("url", PropKind.Url), new("preserveAspect", PropKind.Boolean, false),
            new("interactionTarget", PropKind.Boolean), new("filterMode", PropKind.Choice),
        ],
        ["button"] =
        [
            new("label", PropKind.String, ""), new("tint", PropKind.Color), new("icon", PropKind.Sprite), new("iconTint", PropKind.Color, "white"),
            new("colors", PropKind.Object), new("labelColor", PropKind.Color), new("textSplit", PropKind.Number, DefaultTextSplit),
        ],
        ["slider"] =
        [
            new("valueType", PropKind.Choice, "float"), new("value", PropKind.Value), new("min", PropKind.Number, 0f), new("max", PropKind.Number, 1f),
            new("integers", PropKind.Boolean, false), new("height", PropKind.Number, DefaultControlHeight),
        ],
        ["checkbox"] = [new("label", PropKind.String), new("state", PropKind.Boolean, false), new("labelFirst", PropKind.Boolean, true)],
        ["textField"] = [new("text", PropKind.String, ""), new("prompt", PropKind.String), new("password", PropKind.Boolean, false), new("richText", PropKind.Boolean, false)],
        ["progressBar"] =
        [
            new("value", PropKind.Number, 0f), new("color", PropKind.Color, "dark"), new("fillColor", PropKind.Color, "highlight"),
            new("height", PropKind.Number, DefaultControlHeight), new("power", PropKind.Number),
        ],
        ["radio"] = [new("valueType", PropKind.Choice), new("value", PropKind.Value), new("label", PropKind.String)],
        ["tabs"] =
        [
            new("labels", PropKind.List), new("selected", PropKind.Integer, 0), new("tabHeight", PropKind.Number, DefaultTabHeight),
            new("tabSpacing", PropKind.Number, DefaultTabSpacing), new("tabColor", PropKind.Color, "button"), new("selectedColor", PropKind.Color, "highlight"),
            new("tabTextColor", PropKind.Color),
        ],
        ["dropdown"] =
        [
            new("options", PropKind.List), new("valueType", PropKind.Choice, "string"), new("value", PropKind.Value),
            new("height", PropKind.Number, DefaultDropdownHeight), new("optionHeight", PropKind.Number, DefaultControlHeight),
            new("optionSpacing", PropKind.Number, DefaultOptionSpacing), new("listGap", PropKind.Number, DefaultListGap),
            new("color", PropKind.Color, "button"), new("optionColor", PropKind.Color, "mid"), new("selectedColor", PropKind.Color, "highlight"),
            new("open", PropKind.Boolean, false),
        ],
    };

    public static PropSpec Of(string type, string name) =>
        ByType.GetValueOrDefault(type)?.FirstOrDefault(prop => prop.Name == name)
            ?? Common.FirstOrDefault(prop => prop.Name == name)
            ?? throw new ArgumentException($"{type} has no prop {name}", nameof(name));
}
