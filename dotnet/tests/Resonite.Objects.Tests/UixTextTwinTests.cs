using System.Text.Json.Nodes;
using Resonite.Code.Ui;
using Resonite.Objects.Uix;

namespace Resonite.Objects.Tests;

public class UixTextTwinTests
{
    private static readonly string TwinDirectory = Path.Combine(RepositoryPaths.Root, "external", "Resonite.Code", "fixtures", "ui", "specs");

    public static TheoryData<string> Names => new(["buttons", "controls", "controls-plain", "panel", "rows", "tabs", "tabs-radiant"]);

    private static UixDocument FromText(string name)
    {
        string path = Path.Combine(TwinDirectory, name + ".rcode");
        var read = UiText.Read(File.ReadAllText(path));
        Assert.False(read.HasErrors, string.Join("\n", read.Findings));
        return UixSpec.Parse(Assert.Single(read.Uis).Spec, path);
    }

    private static string Canonical(UixDocument document) => string.Join("\n", Describe(document.Root, document.Name + document.RadiantStyle));

    private static IEnumerable<string> Describe(UixElement element, string path)
    {
        yield return $"{path}|{element.Type}|{element.Id}|{element.Label}|{element.Props.ToJsonString()}|{element.Style?.ToJsonString()}|{element.Bind?.ToJsonString()}|{element.Actions?.ToJsonString()}";
        foreach (var child in element.Children.SelectMany((child, index) => Describe(child, $"{path}/{index}")))
            yield return child;
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void A_ui_block_reads_to_the_record_its_json_twin_reads_to(string name)
    {
        var json = UixSpec.Read(Path.Combine(RepositoryPaths.Root, "fixtures", "uix", name + ".json"));
        Assert.Equal(Canonical(json), Canonical(FromText(name)));
    }

    [Fact]
    public void A_twin_with_one_prop_changed_reads_to_a_different_record()
    {
        string path = Path.Combine(TwinDirectory, "panel.rcode");
        var read = UiText.Read(File.ReadAllText(path));
        var spec = (JsonObject)Assert.Single(read.Uis).Spec.DeepClone();
        spec["spec"]!["props"] = new JsonObject { ["size"] = new JsonArray(1, 2) };
        Assert.NotEqual(Canonical(UixSpec.Read(Path.Combine(RepositoryPaths.Root, "fixtures", "uix", "panel.json"))), Canonical(UixSpec.Parse(spec, path)));
    }
}
