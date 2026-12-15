using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Resonite.Assets.DataTrees;
using Resonite.Objects.Saving;
using static Resonite.Objects.Tests.SaveTestSupport;

namespace Resonite.Objects.Tests;

public sealed class RecordWriterTests
{
    private static readonly Regex IdPattern = new(SavedLayout["idPattern"]!.GetValue<string>());

    private static string[] LayoutKeys(string name) => SavedLayout[name]!.AsArray().Select(key => key!.GetValue<string>()).ToArray();

    private static DataTreeDictionary Crate() => Save(File.ReadAllText(RepositoryPaths.Example("crate.rcode")));

    [Fact]
    public void EveryExampleSaves()
    {
        var examples = Directory.GetFiles(Path.Combine(RepositoryPaths.Root, "examples"), "*.rcode");
        Assert.NotEmpty(examples);
        foreach (var example in examples)
            Assert.Equal(LayoutKeys("rootKeys"), Save(File.ReadAllText(example)).Children.Keys);
    }

    [Fact]
    public void RootAndSlotKeysFollowTheEngineOrder()
    {
        var record = Crate();
        Assert.Equal(LayoutKeys("rootKeys"), record.Children.Keys);
        var slots = Slots(Object(record)).ToList();
        Assert.Equal(2, slots.Count);
        foreach (var slot in slots)
        {
            Assert.Equal(LayoutKeys("slotKeys"), slot.Children.Keys);
            foreach (var entry in ((DataTreeList)FieldData(slot, "Components")).Children.Cast<DataTreeDictionary>())
                Assert.Equal(LayoutKeys("componentEntryKeys"), entry.Children.Keys);
        }
    }

    [Fact]
    public void HeaderCarriesTheProfile()
    {
        var record = Crate();
        Assert.Equal("2026.12.15.39", ((DataTreeValue)record["VersionNumber"]).Value);
        var flags = (DataTreeDictionary)record["FeatureFlags"];
        Assert.Equal(Profile.FeatureFlags.Select(flag => flag.Key), flags.Children.Keys);
        Assert.Equal(10, flags.Children.Count);
    }

    [Fact]
    public void IdsAreUniqueAndEveryReferenceResolves()
    {
        var record = Crate();
        var declared = new List<string>();
        var referenced = new List<string>();
        CollectIds(Object(record), null, declared, referenced);

        Assert.All(declared, id => Assert.Matches(IdPattern, id));
        Assert.Equal(declared.Count, declared.Distinct().Count());
        Assert.NotEmpty(referenced);
        Assert.All(referenced, id => Assert.Contains(id, declared));
    }

    [Fact]
    public void ReferencesPointAtTheElementTheTextNames()
    {
        var record = Crate();
        var root = Object(record);
        var mesh = ComponentOfType(record, root, "[FrooxEngine]FrooxEngine.BoxMesh");
        var material = ComponentOfType(record, root, "[FrooxEngine]FrooxEngine.PBS_Metallic");
        var renderer = ComponentOfType(record, root, "[FrooxEngine]FrooxEngine.MeshRenderer");

        Assert.Equal(((DataTreeValue)mesh["ID"]).Value, ((DataTreeValue)FieldData(renderer, "Mesh")).Value);
        var materials = ((DataTreeList)FieldData(renderer, "Materials")).Children.Cast<DataTreeDictionary>().ToList();
        Assert.Single(materials);
        Assert.Equal(((DataTreeValue)material["ID"]).Value, ((DataTreeValue)materials[0]["Data"]).Value);
    }

    [Fact]
    public void TypesAreEncodedWithTheirVersions()
    {
        var record = Crate();
        var types = ((DataTreeList)record["Types"]).Children.Select(type => ((DataTreeValue)type).Value).ToList();
        Assert.Contains("[FrooxEngine]FrooxEngine.DynamicValueVariable<string>", types);
        Assert.Contains("[FrooxEngine]FrooxEngine.ValueField<bool>", types);
        Assert.Equal(types.Count, types.Distinct().Count());

        var versions = (DataTreeDictionary)record["TypeVersions"];
        Assert.Equal(["[FrooxEngine]FrooxEngine.BoxCollider"], versions.Children.Keys);
        Assert.Equal(1, ((DataTreeValue)versions["[FrooxEngine]FrooxEngine.BoxCollider"]).Value);
    }

    [Fact]
    public void ValuesAreEncodedTheWayTheEngineSavesThem()
    {
        var record = Crate();
        var root = Object(record);

        Assert.Equal([0, 0.5, 0], Numbers(FieldData(root, "Position")));
        var rotation = Numbers(FieldData(root, "Rotation"));
        Assert.Equal(4, rotation.Length);
        var half = 45 * Math.PI / 360;
        Assert.Equal(0, rotation[0], 6);
        Assert.Equal(Math.Sin(half), rotation[1], 6);
        Assert.Equal(0, rotation[2], 6);
        Assert.Equal(Math.Cos(half), rotation[3], 6);

        var material = ComponentOfType(record, root, "[FrooxEngine]FrooxEngine.PBS_Metallic");
        var color = ((DataTreeList)FieldData(material, "AlbedoColor")).Children.Select(item => ((DataTreeValue)item).Value).ToList();
        Assert.Equal(5, color.Count);
        Assert.Equal("sRGB", color[4]);
        Assert.Equal((double)0.6f, color[0]);

        var renderer = ComponentOfType(record, root, "[FrooxEngine]FrooxEngine.MeshRenderer");
        Assert.Equal("On", ((DataTreeValue)FieldData(renderer, "ShadowCastMode")).Value);
        Assert.Equal("supply crate", ((DataTreeValue)FieldData(root, "Tag")).Value);
        Assert.Equal("Supply Crate", ((DataTreeValue)FieldData(root, "Name")).Value);
    }

    // Elements.Core DataTreeValue stores a Uri as "@" and its text and doubles the "@" of a string that starts with one.
    [Fact]
    public void UrlsAndStringsThatStartWithAnAtAreEncodedApart()
    {
        var record = Save("""
            object "@Home" {
              var Links/Page: Uri = "https://example.com/page"
              var Links/Handle: string = "@someone"
              var Links/Single: string = "@"
            }
            """);
        var root = Object(record);
        Assert.Equal("@@Home", ((DataTreeValue)FieldData(root, "Name")).Value);
        var values = ComponentData(root).Select(component => ((DataTreeValue)FieldData(component, "Value")).Value).ToList();
        Assert.Equal(["@https://example.com/page", "@@someone", "@"], values);
    }

    // floatQ.EulerRad is yaw, then pitch, then roll: the product of the axis rotations about Y, X and Z.
    [Fact]
    public void EulerOnEveryAxisIsTheYawPitchRollProduct()
    {
        var record = Save("object Tilted { Rotation = euler(30, 45, 60) }");
        var rotation = Numbers(FieldData(Object(record), "Rotation"));
        var expected = Multiply(Multiply(Axis(0, 1, 0, 45), Axis(1, 0, 0, 30)), Axis(0, 0, 1, 60));
        for (var component = 0; component < 4; component++)
            Assert.Equal(expected[component], rotation[component], 6);
    }

    private static double[] Axis(double x, double y, double z, double degrees)
    {
        var half = degrees * Math.PI / 360;
        return [x * Math.Sin(half), y * Math.Sin(half), z * Math.Sin(half), Math.Cos(half)];
    }

    private static double[] Multiply(double[] left, double[] right) =>
    [
        left[3] * right[0] + left[0] * right[3] + left[1] * right[2] - left[2] * right[1],
        left[3] * right[1] - left[0] * right[2] + left[1] * right[3] + left[2] * right[0],
        left[3] * right[2] + left[0] * right[1] - left[1] * right[0] + left[2] * right[3],
        left[3] * right[3] - left[0] * right[0] - left[1] * right[1] - left[2] * right[2],
    ];

    [Fact]
    public void UnsetSlotPropertiesKeepTheEngineDefaults()
    {
        var lid = Slots(Object(Crate())).Single(slot => (string?)((DataTreeValue)FieldData(slot, "Name")).Value == "Lid");
        Assert.True(((DataTreeValue)FieldData(lid, "Tag")).IsNull);
        Assert.Equal(true, ((DataTreeValue)FieldData(lid, "Active")).Value);
        Assert.Equal(true, ((DataTreeValue)FieldData(lid, "Persistent")).Value);
        Assert.Equal(0L, ((DataTreeValue)FieldData(lid, "OrderOffset")).Value);
        Assert.Equal([0, 0, 0, 1], Numbers(FieldData(lid, "Rotation")));
        Assert.Equal([1, 1, 1], Numbers(FieldData(lid, "Scale")));
    }

    [Fact]
    public void UniformScaleBecomesThreeEqualComponents()
    {
        var record = Save("object Big { Scale = 2 }");
        Assert.Equal([2, 2, 2], Numbers(FieldData(Object(record), "Scale")));
    }

    [Fact]
    public void ADynamicVariableBecomesItsComponents()
    {
        var record = Crate();
        var root = Object(record);
        var space = ComponentOfType(record, root, "[FrooxEngine]FrooxEngine.DynamicVariableSpace");
        Assert.Equal("Crate", ((DataTreeValue)FieldData(space, "SpaceName")).Value);
        var variable = ComponentOfType(record, root, "[FrooxEngine]FrooxEngine.DynamicValueVariable<string>");
        Assert.Equal("Crate/Label", ((DataTreeValue)FieldData(variable, "VariableName")).Value);
        Assert.Equal("Supplies", ((DataTreeValue)FieldData(variable, "Value")).Value);
    }

    [Fact]
    public void AReferencedMemberTheTextLeavesUnsetIsWrittenByItsIdAlone()
    {
        var record = Save("""
            object Pair {
              ValueField<int> as source
              ValueField<int> as shown
              ValueCopy<int> { Source = @source.Value; Target = @shown.Value }
            }
            """);
        var root = Object(record);
        var fields = ComponentData(root).Where(data => !data.Children.ContainsKey("Source")).ToList();
        Assert.Equal(2, fields.Count);
        var copy = ComponentData(root).Single(data => data.Children.ContainsKey("Source"));
        foreach (var field in fields)
        {
            Assert.False(field.Children.ContainsKey("Value"));
            var id = ((DataTreeValue)field["Value-ID"]).Value;
            Assert.Contains(id, new[] { ((DataTreeValue)FieldData(copy, "Source")).Value, ((DataTreeValue)FieldData(copy, "Target")).Value });
        }
    }

    [Fact]
    public void AReferenceToASlotMemberUsesTheSlotFieldId()
    {
        var record = Save("""
            object Thing as thing {
              ValueField<float3> as source
              ValueCopy<float3> { Source = @source.Value; Target = @thing.Position }
            }
            """);
        var root = Object(record);
        var copy = ComponentData(root).Single(data => data.Children.ContainsKey("Target"));
        Assert.Equal(((DataTreeValue)((DataTreeDictionary)root["Position"])["ID"]).Value, ((DataTreeValue)FieldData(copy, "Target")).Value);
    }

    [Fact]
    public void AGraphIsRefusedNotDropped()
    {
        var source = File.ReadAllText(Path.Combine(RepositoryPaths.Root, "external", "Resonite.Code", "examples", "sliding_door.rcode"));
        var refusal = Assert.Throws<ObjectSaveException>(() => Save(source));
        Assert.Contains("Door Logic", refusal.Message);
    }

    [Fact]
    public void AnExternalIsRefused()
    {
        var source = """
            object Pointer {
              external target: Slot = "Some/Where"
              ValueField<int> { Value = 1 }
            }
            """;
        var refusal = Assert.Throws<ObjectSaveException>(() => ObjectSaver.Build(source, Catalog, Profile));
        Assert.Contains("target", refusal.Message);
    }

    [Fact]
    public void ATextWithErrorsIsNotSaved()
    {
        var outcome = ObjectSaver.Build("object Broken { NoSuchComponent }", Catalog, Profile);
        Assert.True(outcome.Check.HasErrors);
        Assert.Null(outcome.Tree);
    }

    [Fact]
    public void TheObjectIsChosenByName()
    {
        const string source = "object First { Tag = \"one\" }\nobject Second { Tag = \"two\" }";
        Assert.Throws<ObjectSaveException>(() => ObjectSaver.Build(source, Catalog, Profile));
        var record = Save(source, "Second");
        Assert.Equal("two", ((DataTreeValue)FieldData(Object(record), "Tag")).Value);
        Assert.Throws<ObjectSaveException>(() => ObjectSaver.Build(source, Catalog, Profile, "Third"));
    }

    private static void CollectIds(DataTreeNode node, string? key, List<string> declared, List<string> referenced)
    {
        switch (node)
        {
            case DataTreeDictionary dictionary:
                foreach (var (childKey, child) in dictionary.Children)
                    CollectIds(child, childKey, declared, referenced);
                break;
            case DataTreeList list:
                foreach (var child in list.Children)
                    CollectIds(child, null, declared, referenced);
                break;
            case DataTreeValue { Value: string text }:
                if (key is "ID" or "ParentReference" || key?.EndsWith("-ID", StringComparison.Ordinal) == true)
                    declared.Add(text);
                else if (IdPattern.IsMatch(text))
                    referenced.Add(text);
                break;
        }
    }
}
