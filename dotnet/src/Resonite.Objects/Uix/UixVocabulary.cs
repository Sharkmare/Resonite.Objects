using System.Text.Json;
using System.Text.Json.Nodes;
using Resonite.Code.Ui;

namespace Resonite.Objects.Uix;

public static class UixVocabulary
{
    public const string Format = UiVocabulary.Format;
    public const int FormatVersion = UiVocabulary.FormatVersion;
    public const string FileName = "uix-vocabulary.json";

    private static readonly string[] HexForms = ["#rgb", "#rgba", "#rrggbb", "#rrggbbaa"];
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public static JsonObject Build()
    {
        var types = new JsonObject();
        foreach (string type in UixSpec.WrittenTypes)
        {
            string[] props = type == "repeat" ? UixSpec.RepeatProps : [.. UixSpec.CommonProps, .. UixSpec.TypeProps[type]];
            types[type] = new JsonObject
            {
                ["props"] = Strings(props),
                ["container"] = UixSpec.IsContainer(type),
                ["bind"] = UixSpec.BindTypes.Contains(type),
                ["action"] = UixSpec.ActionTypes.Contains(type),
                ["propSpecs"] = Specs(type == "repeat" ? PropSpecs.Repeat : [.. PropSpecs.Common, .. PropSpecs.ByType[type]]),
            };
        }

        return new JsonObject
        {
            ["format"] = Format,
            ["formatVersion"] = FormatVersion,
            ["types"] = types,
            ["topKeys"] = Strings(UixSpec.TopKeys),
            ["stylePresets"] = Strings(UixSpec.StylePresets),
            ["elementKeys"] = Strings(UixSpec.ElementKeys),
            ["repeatKeys"] = Strings(UixSpec.RepeatKeys),
            ["bindKeys"] = Strings(UixSpec.BindKeys),
            ["styleKeys"] = Strings(UixSpec.StyleKeys),
            ["valueTypes"] = new JsonObject
            {
                ["slider"] = Strings(UixSpec.SliderValueTypes),
                ["radio"] = Strings(UixSpec.RadioValueTypes),
                ["dropdown"] = Strings(UixSpec.RadioValueTypes),
            },
            ["colors"] = new JsonObject
            {
                ["names"] = Strings(UixValues.ColorNames.Order(StringComparer.Ordinal)),
                ["hexForms"] = Strings(HexForms),
            },
        };
    }

    public static string Text() => JsonSerializer.Serialize(Build(), Indented).ReplaceLineEndings("\n") + "\n";

    private static JsonObject Specs(IEnumerable<PropSpec> props)
    {
        var specs = new JsonObject();
        foreach (var prop in props)
        {
            var entry = new JsonObject { ["kind"] = JsonNamingPolicy.CamelCase.ConvertName(prop.Kind.ToString()) };
            if (prop.Default is { } value)
                entry["default"] = JsonSerializer.SerializeToNode(value, value.GetType());
            specs[prop.Name] = entry;
        }

        return specs;
    }

    private static JsonArray Strings(IEnumerable<string> values) => new([.. values.Select(value => (JsonNode)JsonValue.Create(value)!)]);
}
