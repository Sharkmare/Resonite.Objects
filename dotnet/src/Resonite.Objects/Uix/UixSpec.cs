using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Resonite.Objects.Text;

namespace Resonite.Objects.Uix;

// A saved object is refused where the mod would warn and build on, so all problems are thrown at once.
/// <summary>Reads a UI spec in the vocabulary of our internal EX0Link mod's buildUIX (docs/uix.md).</summary>
public static class UixSpec
{
    public const string DefaultName = "UIX";
    public const string GeneratedIdPrefix = "ui_";
    public const string SlotIdSuffix = "_slot";

    public static readonly string[] WrittenTypes =
        ["canvas", "panel", "vstack", "hstack", "grid", "scroll", "overlay", "spacer", "text", "image", "rawImage",
         "button", "slider", "checkbox", "textField", "progressBar", "radio", "repeat", "tabs", "dropdown"];
    public static readonly string[] ContainerTypes = ["panel", "vstack", "hstack", "grid", "scroll", "overlay"];
    public static readonly string[] ActionTypes = ["button", "checkbox"];
    public static readonly string[] BindTypes = ["slider", "checkbox", "textField", "progressBar", "radio", "dropdown"];
    public static readonly string[] SliderValueTypes = ["float", "double", "int", "long"];
    public static readonly string[] RadioValueTypes = ["bool", "int", "long", "float", "double", "string"];
    public const int MaxRepeatCount = 2000;

    private static readonly Dictionary<string, string> LaterTypes = new(StringComparer.Ordinal);

    internal static readonly string[] TopKeys = ["name", "stylePreset", "styles", "spec"];
    private static readonly string[] LiveOnlyKeys = ["parentId", "atomic", "dryRun", "verify", "verifyStrict", "verifyFrames"];
    internal static readonly string[] ElementKeys = ["type", "id", "props", "style", "children", "bind", "action"];
    internal static readonly string[] RepeatKeys = ["type", "props", "children"];
    internal static readonly string[] RepeatProps = ["count", "start", "var"];
    internal static readonly string[] StylePresets = ["radiant", "none"];
    internal static readonly string[] BindKeys = ["targetId", "member", "dynvar"];
    internal static readonly string[] CommonProps = ["name", "active", "anchorMin", "anchorMax", "offsetMin", "offsetMax", "pivot", "ignoreLayout", "fitContent"];

    internal static readonly Dictionary<string, string[]> TypeProps = new(StringComparer.Ordinal)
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
        ["button"] = ["label", "tint", "icon", "iconTint", "colors", "labelColor", "textSplit"],
        ["slider"] = ["valueType", "value", "min", "max", "integers", "height"],
        ["checkbox"] = ["label", "state", "labelFirst"],
        ["textField"] = ["text", "prompt", "password", "richText"],
        ["progressBar"] = ["value", "color", "fillColor", "height", "power"],
        ["radio"] = ["valueType", "value", "label"],
        ["tabs"] = ["labels", "selected", "tabHeight", "tabSpacing", "tabColor", "selectedColor", "tabTextColor"],
        ["dropdown"] = ["options", "valueType", "value", "height", "optionHeight", "optionSpacing", "listGap", "color", "optionColor", "selectedColor", "open"],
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

    public static UixDocument Parse(string json, string source = "the spec") =>
        Parse(JsonNode.Parse(json) as JsonObject ?? throw new UixSpecException([$"{source} is not a JSON object"], source), source);

    // A spec held as a tree reads to the record its text reads to.
    public static UixDocument Parse(JsonObject root, string source = "the spec")
    {
        var reader = new Reader(root);
        var document = reader.Document();
        if (reader.Problems.Count > 0)
            throw new UixSpecException(reader.Problems, source);
        return document;
    }

    // tabs holds its pages, one per label, under a host it makes.
    public static bool IsContainer(string type) => ContainerTypes.Contains(type) || type == "tabs";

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
            if (!StylePresets.Contains(preset))
                Problems.Add($"unknown stylePreset '{preset}'; valid presets: {string.Join(", ", StylePresets)}");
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

            foreach (var (key, value) in node)
            {
                if (!ElementKeys.Contains(key))
                    Problems.Add($"element '{label}': unknown element key '{key}'; valid keys: {string.Join(", ", ElementKeys)}");
            }

            if (type is null)
                Problems.Add($"element '{label}' has no 'type'; valid types: {string.Join(", ", WrittenTypes)}");
            else if (LaterTypes.TryGetValue(type, out string? reason))
                Problems.Add($"element '{label}': type '{type}' {reason}");
            else if (type == "repeat")
                Problems.Add($"element '{label}': a repeat stamps the children of a container, so it cannot stand where one element is read");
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
            JsonObject? bind = node["bind"] is { } bindNode ? Bind(bindNode, type, label) : null;
            JsonNode? actions = node["action"] is { } actionNode ? Actions(actionNode, type, label) : null;
            if (type == "radio")
            {
                if (bind is null)
                    Problems.Add($"element '{label}': a radio needs 'bind', the field its option is written into");
                if (!props.ContainsKey("value"))
                    Problems.Add($"element '{label}': a radio needs props.value, the option it selects");
                if (!props.ContainsKey("valueType"))
                    Problems.Add($"element '{label}': a radio needs props.valueType, since a saved object has no bound field to read the type from; valid: {string.Join(", ", RadioValueTypes)}");
            }
            CheckValueType(type, props, label);
            if (type == "dropdown")
                CheckOptions(props, label);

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
                            children.AddRange(Children(childObject));
                        else
                            Problems.Add($"element '{label}': a child is {child?.GetValueKind().ToString() ?? "null"}, expected an object with 'type'");
            }

            if (type == "tabs")
                CheckTabs(props, children.Count, label);
            return new UixElement(type ?? "", id, label, props, style, children, bind, actions);
        }

        private void CheckTabs(JsonObject props, int pages, string label)
        {
            if (props["labels"] is not JsonArray labels)
            {
                Problems.Add($"element '{label}': tabs needs props.labels, the tab titles; its children are the pages, one per label");
                return;
            }
            if (labels.Count == 0)
                Problems.Add($"element '{label}': tabs needs at least one label");
            else if (pages != labels.Count)
                Problems.Add($"element '{label}': tabs has {labels.Count} labels and {pages} children; give one page per label");
            if (props["selected"] is { } selectedNode && Integer(selectedNode, $"element '{label}' props.selected") is { } selected && (selected < 0 || selected >= labels.Count))
                Problems.Add($"element '{label}': props.selected {selected} is outside 0..{labels.Count - 1}");
        }

        private void CheckOptions(JsonObject props, string label)
        {
            if (props["options"] is not JsonArray { Count: > 0 } options)
            {
                Problems.Add($"element '{label}': a dropdown needs props.options, an array of labels or of {{label, value}} objects");
                return;
            }
            for (int index = 0; index < options.Count; index++)
                if (options[index] is JsonObject option)
                {
                    foreach (var (key, _) in option)
                        if (key is not ("label" or "value"))
                            Problems.Add($"element '{label}': options[{index}] has unknown key '{key}'; valid keys: label, value");
                    if (option["label"] is null)
                        Problems.Add($"element '{label}': options[{index}] needs 'label'");
                }
        }

        // A repeat owns no slot, so it is expanded here into its template, stamped once per copy.
        private IEnumerable<UixElement> Children(JsonObject child)
        {
            if (child["type"] is not JsonValue typeValue || typeValue.GetValueKind() != JsonValueKind.String || typeValue.GetValue<string>() != "repeat")
                return [Element(child, isRoot: false)];

            string label = $"repeat#{_autoIndex++}";
            foreach (var (key, _) in child)
                if (key == "id")
                    Problems.Add($"element '{label}': a repeat owns no slot, so it has no id; put ids on the template (\"row{{i}}\")");
                else if (!RepeatKeys.Contains(key))
                    Problems.Add($"element '{label}': unknown repeat key '{key}'; valid keys: {string.Join(", ", RepeatKeys)}");
            var props = child["props"] as JsonObject ?? [];
            foreach (var (key, _) in props)
                if (!RepeatProps.Contains(key))
                    Problems.Add($"element '{label}': unknown prop '{key}' for 'repeat'; valid props: {string.Join(", ", RepeatProps)}");
            int? count = Integer(props["count"], $"element '{label}' props.count");
            if (count is null)
                Problems.Add($"element '{label}': a repeat needs props.count, the number of copies");
            else if (count is < 0 or > MaxRepeatCount)
                Problems.Add($"element '{label}': props.count must be 0..{MaxRepeatCount} (got {count})");
            int start = props["start"] is { } startNode ? Integer(startNode, $"element '{label}' props.start") ?? 0 : 0;
            string name = props["var"] is { } varNode ? Text(varNode, $"element '{label}' props.var") ?? "i" : "i";
            if (name.Length == 0 || !name.All(character => char.IsLetterOrDigit(character) || character == '_'))
                Problems.Add($"element '{label}': props.var '{name}' must be letters, digits or _");
            if (child["children"] is not JsonArray { Count: 1 } templates || templates[0] is not JsonObject template)
            {
                Problems.Add($"element '{label}': a repeat needs exactly one child, the template it stamps props.count times");
                return [];
            }
            if (count is not (>= 0 and <= MaxRepeatCount))
                return [];

            string raw = template.ToJsonString();
            string indexToken = "{" + name + "}", ordinalToken = "{" + name + "1}", countToken = name == "i" ? "{n}" : "{" + name + "N}";
            var stamped = new List<UixElement>();
            for (int copy = 0; copy < count; copy++)
            {
                int index = start + copy;
                string text = raw.Replace(ordinalToken, (index + 1).ToString(CultureInfo.InvariantCulture))
                    .Replace(indexToken, index.ToString(CultureInfo.InvariantCulture)).Replace(countToken, count.Value.ToString(CultureInfo.InvariantCulture));
                if (JsonNode.Parse(text) is JsonObject copyObject)
                    stamped.AddRange(Children(copyObject));
            }
            return stamped;
        }

        // A bind is {targetId: "#id" or "#id:slot", member?} for a field here, or {dynvar: "Space/Name"}.
        private JsonObject? Bind(JsonNode bind, string? type, string label)
        {
            if (type is not null && !BindTypes.Contains(type))
            {
                Problems.Add($"element '{label}': a {type} takes no bind; bind {string.Join(", ", BindTypes)}");
                return null;
            }
            if (bind is not JsonObject bindObject)
            {
                Problems.Add($"element '{label}': 'bind' is {{targetId, member?}} or {{dynvar: \"Space/Name\"}}");
                return null;
            }
            foreach (var (key, _) in bindObject)
                if (!BindKeys.Contains(key))
                    Problems.Add($"element '{label}': unknown bind key '{key}'; valid keys: {string.Join(", ", BindKeys)}");
            if (bindObject["dynvar"] is { } dynvarNode)
            {
                if (bindObject.ContainsKey("targetId") || bindObject.ContainsKey("member"))
                    Problems.Add($"element '{label}': bind.dynvar names the field on its own; drop targetId and member");
                if (Text(dynvarNode, $"element '{label}' bind.dynvar") is { } path && !IsDynvarPath(path))
                    Problems.Add($"element '{label}': bind.dynvar '{path}' is not Space/Name with one slash and letters, digits, spaces, '-', '.' or '_', so the engine would bind it to nothing");
                return bindObject;
            }
            if (bindObject["targetId"] is not { } targetNode || Text(targetNode, $"element '{label}' bind.targetId") is not { } target)
            {
                Problems.Add($"element '{label}': bind needs targetId (\"#id\" of an element built earlier) or dynvar");
                return null;
            }
            if (!target.StartsWith('#'))
                Problems.Add($"element '{label}': bind.targetId '{target}' names a field by RefID in a live world; a saved object binds its own elements by \"#id\" or a dynvar");
            if (bindObject["member"] is { } memberNode)
                Text(memberNode, $"element '{label}' bind.member");
            return bindObject;
        }

        // DynamicVariableHelper.ParsePath and IsValidName: a space, one slash, a name.
        private static bool IsDynvarPath(string path)
        {
            var parts = path.Split('/');
            return parts.Length == 2 && parts.All(part => part.Length > 0 && part.All(character => char.IsLetterOrDigit(character) || character is ' ' or '-' or '.' or '_'));
        }

        private void CheckValueType(string? type, JsonObject props, string label)
        {
            if (props["valueType"] is not { } node || Text(node, $"element '{label}' props.valueType") is not { } valueType)
                return;
            string[]? valid = type switch { "slider" => SliderValueTypes, "radio" or "dropdown" => RadioValueTypes, _ => null };
            if (valid is not null && !valid.Contains(valueType))
                Problems.Add($"element '{label}': props.valueType '{valueType}' is not a {type} type; valid: {string.Join(", ", valid)}");
        }

        // Only the shape is read here, since PressActions owns the kinds and their keys.
        private JsonNode? Actions(JsonNode action, string? type, string label)
        {
            if (type is not null && !ActionTypes.Contains(type))
            {
                Problems.Add($"element '{label}': a {type} takes no action; press actions go on {string.Join(", ", ActionTypes)}");
                return null;
            }
            if (action is JsonObject || action is JsonArray { Count: > 0 } list && list.All(entry => entry is JsonObject))
                return action.DeepClone();
            Problems.Add($"element '{label}': 'action' is an object {{ kind, ... }} or a non-empty array of them");
            return null;
        }

        private int? Integer(JsonNode? node, string what)
        {
            if (node is null)
                return null;
            if (node.GetValueKind() == JsonValueKind.Number && node.AsValue().TryGetValue(out int value))
                return value;
            Problems.Add($"{what} is an integer");
            return null;
        }

        private void CheckId(string? id)
        {
            if (id is null)
                return;
            if (!RcodeText.IsIdentifier(id) || id.EndsWith(SlotIdSuffix, StringComparison.Ordinal))
                Problems.Add($"element id '{id}' must be a Resonite Code identifier (a letter or _, then letters, digits or _) not ending in {SlotIdSuffix}");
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

        // A sheet name, or an object whose "$use" names sheets merged in first, later keys winning.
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
