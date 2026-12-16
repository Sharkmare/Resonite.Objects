using System.Text.Json;
using System.Text.Json.Nodes;

namespace Resonite.Objects.Uix;

/// <summary>The names a UI spec may use, read from the tables UixSpec checks against.</summary>
public static class UixVocabulary
{
    public const string Format = "resonite-objects-uix-vocabulary";
    public const int FormatVersion = 1;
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

    /// <summary>The file's text: indented, LF line ends and a final newline, so a regenerated file diffs clean.</summary>
    public static string Text() => JsonSerializer.Serialize(Build(), Indented).ReplaceLineEndings("\n") + "\n";

    private static JsonArray Strings(IEnumerable<string> values) => new([.. values.Select(value => (JsonNode)JsonValue.Create(value)!)]);
}
