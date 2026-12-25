using System.Text.Json.Nodes;
using Resonite.Objects.Uix;

namespace Resonite.Objects.Tests;

public class UixVocabularyTests
{
    private const string MadeUp = "madeUpName";
    private static readonly JsonObject Vocabulary = UixVocabulary.Build();
    private static readonly string CommittedPath = Path.Combine(RepositoryPaths.Root, "fixtures", "uix", UixVocabulary.FileName);

    public static TheoryData<string> TypeNames => new(((JsonObject)Vocabulary["types"]!).Select(type => type.Key));

    private static IEnumerable<string> Listed(string key) => ((JsonArray)Vocabulary[key]!).Select(value => value!.GetValue<string>());

    private static string Spec(string element, string top = "") =>
        $$"""{ {{top}} "spec": { "type": "canvas", "children": [ {{element}} ] } }""";

    private static IReadOnlyList<string> Problems(string json)
    {
        try
        {
            UixSpec.Parse(json);
            return [];
        }
        catch (UixSpecException refused)
        {
            return refused.Problems;
        }
    }

    [Fact]
    public void The_committed_file_is_what_the_generator_writes()
    {
        string committed = File.ReadAllText(CommittedPath).ReplaceLineEndings("\n");
        Assert.True(committed == UixVocabulary.Text(), $"{UixVocabulary.FileName} is out of step; run: resonite-objects uix-vocabulary --out fixtures/uix/{UixVocabulary.FileName}");
    }

    [Fact]
    public void A_prop_carries_the_kind_and_default_the_writer_reads()
    {
        var panel = Vocabulary["types"]!["panel"]!["propSpecs"]!;
        Assert.Equal("color", panel["color"]!["kind"]!.GetValue<string>());
        Assert.Equal((string)PropSpecs.Of("panel", "color").Default!, panel["color"]!["default"]!.GetValue<string>());
        Assert.Null(Vocabulary["types"]!["text"]!["propSpecs"]!["fontSize"]!["default"]);
    }

    [Theory]
    [MemberData(nameof(TypeNames))]
    public void Every_listed_prop_has_a_spec(string type)
    {
        var entry = Vocabulary["types"]![type]!;
        var names = ((JsonArray)entry["props"]!).Select(value => value!.GetValue<string>());
        Assert.Equal(names, ((JsonObject)entry["propSpecs"]!).Select(spec => spec.Key));
    }

    [Fact]
    public void The_vocabulary_names_every_type_the_writer_writes()
    {
        Assert.Equal(UixSpec.WrittenTypes.Order(), ((JsonObject)Vocabulary["types"]!).Select(type => type.Key).Order());
    }

    [Theory]
    [MemberData(nameof(TypeNames))]
    public void Every_listed_prop_of_a_type_is_accepted_and_a_made_up_one_is_refused(string type)
    {
        var props = ((JsonArray)Vocabulary["types"]![type]!["props"]!).Select(value => value!.GetValue<string>()).ToList();
        Assert.NotEmpty(props);
        foreach (string prop in props)
            Assert.DoesNotContain(Problems(Element(type, prop)), problem => problem.Contains($"unknown prop '{prop}'"));
        Assert.Contains(Problems(Element(type, MadeUp)), problem => problem.Contains($"unknown prop '{MadeUp}'"));
    }

    [Theory]
    [MemberData(nameof(TypeNames))]
    public void A_type_is_accepted_by_name(string type)
    {
        Assert.DoesNotContain(Problems(Element(type, null)), problem => problem.Contains($"unknown type '{type}'"));
    }

    [Fact]
    public void A_made_up_type_is_refused()
    {
        Assert.Contains(Problems(Spec($$"""{ "type": "{{MadeUp}}" }""")), problem => problem.Contains($"unknown type '{MadeUp}'"));
    }

    [Fact]
    public void Every_listed_style_key_is_accepted_and_a_made_up_one_is_refused()
    {
        foreach (string key in Listed("styleKeys"))
            Assert.DoesNotContain(Problems(Spec($$"""{ "type": "text", "style": { "{{key}}": 1 } }""")), problem => problem.Contains($"unknown style key '{key}'"));
        Assert.Contains(Problems(Spec($$"""{ "type": "text", "style": { "{{MadeUp}}": 1 } }""")), problem => problem.Contains($"unknown style key '{MadeUp}'"));
    }

    [Fact]
    public void Every_listed_element_key_is_accepted_and_a_made_up_one_is_refused()
    {
        foreach (string key in Listed("elementKeys").Where(key => key != "type"))
            Assert.DoesNotContain(Problems(Spec($$"""{ "type": "button", "{{key}}": 1 }""")), problem => problem.Contains($"unknown element key '{key}'"));
        Assert.Contains(Problems(Spec($$"""{ "type": "button", "{{MadeUp}}": 1 }""")), problem => problem.Contains($"unknown element key '{MadeUp}'"));
    }

    [Fact]
    public void Every_listed_bind_key_is_accepted_and_a_made_up_one_is_refused()
    {
        foreach (string key in Listed("bindKeys"))
            Assert.DoesNotContain(Problems(Spec($$"""{ "type": "slider", "bind": { "{{key}}": "#a" } }""")), problem => problem.Contains($"unknown bind key '{key}'"));
        Assert.Contains(Problems(Spec($$"""{ "type": "slider", "bind": { "{{MadeUp}}": "#a" } }""")), problem => problem.Contains($"unknown bind key '{MadeUp}'"));
    }

    [Fact]
    public void Every_listed_top_key_and_preset_is_accepted_and_a_made_up_one_is_refused()
    {
        foreach (string key in Listed("topKeys").Where(key => key != "spec"))
            Assert.DoesNotContain(Problems(Spec("", $"\"{key}\": 1,")), problem => problem.Contains($"unknown key '{key}'"));
        Assert.Contains(Problems(Spec("", $"\"{MadeUp}\": 1,")), problem => problem.Contains($"unknown key '{MadeUp}'"));
        foreach (string preset in Listed("stylePresets"))
            Assert.DoesNotContain(Problems(Spec("", $"\"stylePreset\": \"{preset}\",")), problem => problem.Contains("unknown stylePreset"));
        Assert.Contains(Problems(Spec("", $"\"stylePreset\": \"{MadeUp}\",")), problem => problem.Contains("unknown stylePreset"));
    }

    [Fact]
    public void Every_listed_value_type_is_accepted_and_a_made_up_one_is_refused()
    {
        foreach (var (type, node) in (JsonObject)Vocabulary["valueTypes"]!)
        {
            foreach (string valueType in ((JsonArray)node!).Select(value => value!.GetValue<string>()))
                Assert.DoesNotContain(Problems(Spec($$"""{ "type": "{{type}}", "props": { "valueType": "{{valueType}}" }, "bind": { "dynvar": "A/B" } }""")), problem => problem.Contains("is not a"));
            Assert.Contains(Problems(Spec($$"""{ "type": "{{type}}", "props": { "valueType": "{{MadeUp}}" }, "bind": { "dynvar": "A/B" } }""")), problem => problem.Contains("is not a"));
        }
    }

    [Fact]
    public void Every_listed_colour_is_read_and_a_made_up_one_is_refused()
    {
        var colors = (JsonObject)Vocabulary["colors"]!;
        foreach (string name in ((JsonArray)colors["names"]!).Select(value => value!.GetValue<string>()))
            _ = UixValues.Color(JsonValue.Create(name), "colour");
        Assert.Throws<UixSpecException>(() => UixValues.Color(JsonValue.Create(MadeUp), "colour"));
        foreach (string form in ((JsonArray)colors["hexForms"]!).Select(value => value!.GetValue<string>()))
            Assert.True(UixValues.TryHex(new string(form.Select(character => character == '#' ? character : '1').ToArray()), out _), form);
        Assert.False(UixValues.TryHex("#12", out _));
    }

    // The canvas is the spec's root and every other type one of its children.
    private static string Element(string type, string? prop)
    {
        string props = prop is null ? "" : $$""", "props": { "{{prop}}": 1 }""";
        return type == "canvas"
            ? $$"""{ "spec": { "type": "canvas"{{props}} } }"""
            : Spec($$"""{ "type": "{{type}}"{{props}} }""");
    }
}
