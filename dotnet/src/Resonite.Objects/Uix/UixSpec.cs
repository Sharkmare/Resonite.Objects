using System.Text.Json;
using System.Text.Json.Nodes;
using Resonite.Objects.Text;

namespace Resonite.Objects.Uix;

// Where the mod warns and builds on, a saved object is refused, so every problem is collected and thrown at once.
/// <summary>Reads a UI spec in the vocabulary of our internal EX0Link mod's buildUIX (docs/uix.md).</summary>
public static class UixSpec
{
    public const string DefaultName = "UIX";
    public const string GeneratedIdPrefix = "ui_";

    public static readonly string[] WrittenTypes = ["canvas", "panel", "vstack", "hstack", "grid", "scroll", "overlay", "spacer", "text", "image", "rawImage"];
    public static readonly string[] ContainerTypes = ["panel", "vstack", "hstack", "grid", "scroll", "overlay"];
    private static readonly string[] LaterTypes = ["button", "slider", "checkbox", "textField", "progressBar", "radio", "tabs", "repeat", "dropdown"];

    private static readonly string[] TopKeys = ["name", "stylePreset", "styles", "spec"];
    private static readonly string[] LiveOnlyKeys = ["parentId", "atomic", "dryRun", "verify", "verifyStrict", "verifyFrames"];
    private static readonly string[] ElementKeys = ["type", "id", "props", "style", "children"];
    private static readonly string[] LaterElementKeys = ["action", "bind"];
    private static readonly string[] CommonProps = ["name", "active", "anchorMin", "anchorMax", "offsetMin", "offsetMax", "pivot", "ignoreLayout", "fitContent"];

    private static readonly Dictionary<string, string[]> TypeProps = new(StringComparer.Ordinal)
    {
        ["canvas"] = ["size", "scale", "grabbable", "collider", "billboard", "title", "titleHeight", "backstop", "fallbackFonts"],
        ["panel"] = ["color", "sprite", "nineSlice"],
        ["vstack"] = ["spacing", "padding", "childAlignment", "forceExpandWidth", "forceExpandHeight"],
        ["hstack"] = ["spacing", "padding", "childAlignment", "forceExpandWidth", "forceExpandHeight"],
        ["grid"] = ["cellSize", "spacing", "childAlignment"],
        ["scroll"] = ["alignment", "lockIn", "fit"],
        ["overlay"] = ["padding", "childAlignment"],
        ["spacer"] = ["size"],
        ["text"] = ["content", "fontSize", "align", "color", "richText", "autoSize", "nullContent", "font"],
        ["image"] = ["color", "url", "preserveAspect", "sprite", "nineSlice", "interactionTarget", "flipHorizontal", "flipVertical"],
        ["rawImage"] = ["color", "url", "preserveAspect", "interactionTarget", "filterMode"],
    };

    // Props the mod takes that a saved object cannot hold yet, with the reason.
    private static readonly Dictionary<string, string> LaterProps = new(StringComparer.Ordinal)
    {
        ["canvas.zwriteBackground"] = "is not written yet",
        ["rawImage.texture"] = "names a component by RefID, and a saved object has no world to look it up in; give url",
        ["rawImage.uvRect"] = "is a Rect, which Resonite.Code does not write yet",
    };

    public static readonly string[] StyleKeys =
    [
        "minWidth", "minHeight", "preferredWidth", "preferredHeight", "flexibleWidth", "flexibleHeight", "width", "height",
        "forceExpandWidth", "forceExpandHeight", "textColor", "buttonColor", "sliderFillColor", "highlightColor",
        "textAlignment", "childAlignment", "buttonTextAlignment", "textAutoSizeMin", "textAutoSizeMax", "textLineHeight",
        "buttonTextPadding", "buttonIconPadding", "requireLockIn", "font", "nineSlice", "buttonSpriteColor",
    ];

    private static readonly string[] LaterStyleKeys = ["buttonSprite", "textFieldSprite"];

    public static UixDocument Read(string path) => Parse(File.ReadAllText(path), path);

    public static UixDocument Parse(string json, string source = "the spec")
    {
        var root = JsonNode.Parse(json) as JsonObject ?? throw new UixSpecException([$"{source} is not a JSON object"]);
        var reader = new Reader(root);
        var document = reader.Document();
        if (reader.Problems.Count > 0)
            throw new UixSpecException(reader.Problems);
        return document;
    }

    public static bool IsContainer(string type) => ContainerTypes.Contains(type);

    private sealed class Reader(JsonObject root)
    {
        private readonly Dictionary<string, JsonObject> _sheets = new(StringComparer.Ordinal);
        private readonly HashSet<string> _ids = new(StringComparer.Ordinal);
        private int _autoIndex;

        public List<string> Problems { get; } = [];

        public UixDocument Document()
        {
            foreach (var (key, _) in root)
            {
                if (LiveOnlyKeys.Contains(key))
                    Problems.Add($"'{key}' belongs to a live build and has no meaning in a saved object");
                else if (!TopKeys.Contains(key))
                    Problems.Add($"unknown key '{key}'; valid keys: {string.Join(", ", TopKeys)}");
            }

            string preset = root["stylePreset"] is { } presetNode ? Text(presetNode, "stylePreset") ?? "radiant" : "radiant";
            if (preset is not ("radiant" or "none"))
                Problems.Add($"unknown stylePreset '{preset}'; valid presets: radiant, none");
            if (root["styles"] is { } styles)
            {
                if (styles is not JsonObject sheets)
                    Problems.Add("'styles' is an object of named style sheets");
                else
                    foreach (var (sheetName, sheet) in sheets)
                        if (sheet is JsonObject sheetObject)
                            _sheets[sheetName] = sheetObject;
                        else
                            Problems.Add($"styles.{sheetName} must be an object");
            }

            if (root["spec"] is not JsonObject spec)
            {
                Problems.Add("'spec' is required: { type: \"canvas\", props?, style?, children? }");
                return new UixDocument(DefaultName, true, new UixElement("canvas", null, "canvas", [], null, []));
            }

            var canvas = Element(spec, isRoot: true);
            string name = root["name"] is { } nameNode ? Text(nameNode, "name") ?? DefaultName
                : canvas.Prop("name") is { } propName ? Text(propName, "canvas props.name") ?? DefaultName : DefaultName;
            return new UixDocument(name, preset == "radiant", canvas);
        }

        private UixElement Element(JsonObject node, bool isRoot)
        {
            string? type = node["type"] is { } typeNode ? Text(typeNode, "element type") : null;
            string? id = node["id"] is { } idNode ? Text(idNode, "element id") : null;
            string label = id ?? (isRoot ? "canvas" : $"{type}#{_autoIndex++}");
            CheckId(id);

            foreach (var (key, _) in node)
            {
                if (LaterElementKeys.Contains(key))
                    Problems.Add($"element '{label}': '{key}' is not written yet");
                else if (!ElementKeys.Contains(key))
                    Problems.Add($"element '{label}': unknown element key '{key}'; valid keys: {string.Join(", ", ElementKeys)}");
            }

            if (type is null)
                Problems.Add($"element '{label}' has no 'type'; valid types: {string.Join(", ", WrittenTypes)}");
            else if (LaterTypes.Contains(type))
                Problems.Add($"element '{label}': type '{type}' is not written yet");
            else if (!WrittenTypes.Contains(type))
                Problems.Add($"element '{label}': unknown type '{type}'; valid types: {string.Join(", ", WrittenTypes)}");
            else if (isRoot != (type == "canvas"))
                Problems.Add(isRoot
                    ? $"element '{label}': a saved UI starts at a canvas, not a {type}"
                    : $"element '{label}': 'canvas' is only valid as the spec root; nest content with panel, vstack or hstack");

            var props = new JsonObject();
            if (node["props"] is { } propsNode)
            {
                if (propsNode is JsonObject given)
                    props = (JsonObject)given.DeepClone();
                else
                    Problems.Add($"element '{label}': 'props' is an object");
            }
            if (type is not null && TypeProps.TryGetValue(type, out var typeProps))
                CheckProps(type, label, props, typeProps);

            JsonObject? style = node["style"] is { } styleNode ? Style(styleNode, label) : null;

            var children = new List<UixElement>();
            if (node["children"] is { } childrenNode)
            {
                if (childrenNode is not JsonArray list)
                    Problems.Add($"element '{label}': 'children' is an array");
                else if (type is not null && type != "canvas" && !IsContainer(type))
                    Problems.Add($"element '{label}': a {type} holds no children; nest them under {string.Join(", ", ContainerTypes)}");
                else
                    foreach (var child in list)
                        if (child is JsonObject childObject)
                            children.Add(Element(childObject, isRoot: false));
                        else
                            Problems.Add($"element '{label}': a child is {child?.GetValueKind().ToString() ?? "null"}, expected an object with 'type'");
            }

            return new UixElement(type ?? "", id, label, props, style, children);
        }

        private void CheckId(string? id)
        {
            if (id is null)
                return;
            if (!RcodeText.IsIdentifier(id) || id.StartsWith(GeneratedIdPrefix, StringComparison.Ordinal))
                Problems.Add($"element id '{id}' must be a Resonite Code identifier (a letter or _, then letters, digits or _) not starting with {GeneratedIdPrefix}");
            else if (!_ids.Add(id))
                Problems.Add($"duplicate element id '{id}'; spec ids are unique within one UI");
        }

        private void CheckProps(string type, string label, JsonObject props, string[] typeProps)
        {
            var known = CommonProps.Concat(typeProps).ToArray();
            foreach (var (key, value) in props)
            {
                if (LaterProps.TryGetValue($"{type}.{key}", out string? reason))
                    Problems.Add($"element '{label}': props.{key} {reason}");
                else if (!known.Contains(key))
                    Problems.Add($"element '{label}': unknown prop '{key}' for '{type}'; valid props: {string.Join(", ", known)}");
                else if (key == "sprite" && value is JsonObject sprite && sprite.ContainsKey("rect"))
                    Problems.Add($"element '{label}': props.sprite.rect is a Rect, which Resonite.Code does not write yet");
            }
        }

        // A sheet name, or an object whose "$use" names sheets merged in first; later keys win.
        private JsonObject? Style(JsonNode style, string label)
        {
            var merged = new JsonObject();
            void Merge(JsonNode? sheetName)
            {
                string? name = sheetName?.GetValueKind() == JsonValueKind.String ? sheetName.GetValue<string>() : null;
                if (name is null || !_sheets.TryGetValue(name, out var sheet))
                {
                    Problems.Add($"element '{label}': style '{name ?? sheetName?.ToJsonString()}' is not defined in styles; defined: {(_sheets.Count == 0 ? "(none)" : string.Join(", ", _sheets.Keys))}");
                    return;
                }
                foreach (var (key, value) in sheet)
                    merged[key] = value?.DeepClone();
            }

            switch (style)
            {
                case JsonValue when style.GetValueKind() == JsonValueKind.String:
                    Merge(style);
                    break;
                case JsonObject inline:
                    if (inline["$use"] is JsonArray uses)
                        foreach (var use in uses)
                            Merge(use);
                    else if (inline["$use"] is { } use)
                        Merge(use);
                    foreach (var (key, value) in inline)
                        if (key != "$use")
                            merged[key] = value?.DeepClone();
                    break;
                default:
                    Problems.Add($"element '{label}': 'style' is an object or a sheet name");
                    return null;
            }

            foreach (var (key, _) in merged)
            {
                if (LaterStyleKeys.Contains(key, StringComparer.OrdinalIgnoreCase))
                    Problems.Add($"element '{label}': style.{key} is not written yet");
                else if (!StyleKeys.Contains(key, StringComparer.OrdinalIgnoreCase))
                    Problems.Add($"element '{label}': unknown style key '{key}'; valid keys: {string.Join(", ", StyleKeys)}");
            }
            return merged;
        }

        private string? Text(JsonNode node, string what)
        {
            if (node.GetValueKind() == JsonValueKind.String)
                return node.GetValue<string>();
            Problems.Add($"{what} is a string");
            return null;
        }
    }
}
