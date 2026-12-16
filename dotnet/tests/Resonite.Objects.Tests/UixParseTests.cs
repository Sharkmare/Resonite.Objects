using System.Text.Json.Nodes;
using Resonite.Objects.Uix;

namespace Resonite.Objects.Tests;

public class UixParseTests
{
    public static TheoryData<string> Fixtures => new(Directory.GetFiles(Path.Combine(RepositoryPaths.Root, "fixtures", "uix"), "*.json").Where(path => Path.GetFileName(path) != UixVocabulary.FileName));

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void A_spec_held_as_a_tree_reads_to_the_record_its_text_reads_to(string path)
    {
        string text = File.ReadAllText(path);
        Assert.Equal(Canonical(UixSpec.Parse(text)), Canonical(UixSpec.Parse((JsonObject)JsonNode.Parse(text)!)));
    }

    [Fact]
    public void A_tree_with_one_prop_changed_reads_to_a_different_record()
    {
        string text = File.ReadAllText(Path.Combine(RepositoryPaths.Root, "fixtures", "uix", "controls.json"));
        var changed = (JsonObject)JsonNode.Parse(text)!;
        changed["spec"]!["props"] = new JsonObject { ["size"] = new JsonArray(1, 2) };
        Assert.NotEqual(Canonical(UixSpec.Parse(text)), Canonical(UixSpec.Parse(changed)));
    }

    [Fact]
    public void The_problems_of_a_tree_carry_the_source_the_caller_named()
    {
        var tree = (JsonObject)JsonNode.Parse("""{ "spec": { "type": "canvas", "children": [ { "type": "text", "props": { "contents": "x" } } ] } }""")!;
        var refused = Assert.Throws<UixSpecException>(() => UixSpec.Parse(tree, "mixer.rcode"));
        Assert.Equal("mixer.rcode", refused.SpecSource);
        Assert.Contains(refused.Problems, problem => problem.Contains("unknown prop 'contents'"));
    }

    [Fact]
    public void A_file_that_is_refused_names_its_path_as_the_source()
    {
        string path = Path.Combine(Path.GetTempPath(), $"uix_{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """{ "spec": { "type": "vstack" } }""");
        try
        {
            Assert.Equal(path, Assert.Throws<UixSpecException>(() => UixSpec.Read(path)).SpecSource);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string Canonical(UixDocument document) => string.Join("\n", Describe(document.Root, document.Name + document.RadiantStyle));

    private static IEnumerable<string> Describe(UixElement element, string path)
    {
        yield return $"{path}|{element.Type}|{element.Id}|{element.Label}|{element.Props.ToJsonString()}|{element.Style?.ToJsonString()}|{element.Bind?.ToJsonString()}|{element.Actions?.ToJsonString()}";
        foreach (var child in element.Children.SelectMany((child, index) => Describe(child, $"{path}/{index}")))
            yield return child;
    }
}
