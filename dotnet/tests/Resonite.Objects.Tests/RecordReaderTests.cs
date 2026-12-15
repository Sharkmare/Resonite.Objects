using Resonite.Assets.DataTrees;
using Resonite.Objects.Reading;
using static Resonite.Objects.Tests.SaveTestSupport;

namespace Resonite.Objects.Tests;

public class RecordReaderTests
{
    private const string Values = """
        object "@Values" as values {
          Tag = null
          Active = false
          Persistent = false
          Position = float3(-0.0, 0.1, 1E-30)
          Rotation = floatQ(0, 0.38268343, 0, 0.9238795)
          Scale = float3(2, 3, 4)
          OrderOffset = -9223372036854775808
          ValueField<uint> { Value = 4294967295 }
          ValueField<ulong> { Value = 18446744073709551615 }
          ValueField<int> as count { Value = -2147483648 }
          ValueField<long> { Value = 9223372036854775807 }
          ValueField<byte> { Value = 255 }
          ValueField<float> { Value = 16777217 }
          ValueField<double> { Value = 0.1 }
          ValueField<string> { Value = "@handle" }
          ValueField<string> { Value = "@" }
          ValueField<string> { Value = "quote \" and \\ and\nline" }
          ValueField<string> { Value = null }
          ValueField<Uri> { Value = "https://example.com/a b" }
          ValueField<colorX> { Value = colorX(1, 0.5, 0.25, 1, sRGBAlpha) }
          ValueField<int3> { Value = int3(1, -2, 3) }
          ValueField<int> as unset
          ValueCopy<int> { Source = @count.Value; Target = @unset.Value }
          BoxCollider { Type = HapticSampler; Offset = float3(0, 1, 0) }
          space Game
          DynamicVariableSpace { SpaceName = "Strict"; OnlyDirectBinding = true }
          var "Game/Two Words": Slot = @two
          var Game/Score: int = 3 as score
          var Game/Empty: float3
          DynamicValueVariable<int> { VariableName = "Game/Kept"; Value = 1; OverrideOnLink = true }
          ValueCopy<int> { Source = @score.Value; Target = @count.Value }
          slot "Two Words" as two {
            ValueCopy<float3> { Source = @values.Position; Target = @two.Scale }
          }
          slot Empty
          slot "index"
        }
        """;

    [Theory]
    [InlineData("crate.rcode")]
    [InlineData("value_copy.rcode")]
    public void Every_example_reads_back_to_the_record_it_was_saved_from(string example)
    {
        var record = Save(File.ReadAllText(RepositoryPaths.Example(example)));
        var readBack = RecordEquality.ReadAndSaveAgain(record, Catalog);
        Assert.True(readBack.Differences.Count == 0, string.Join("\n", readBack.Differences) + "\n" + readBack.Text);
    }

    [Fact]
    public void Every_value_kind_reads_back_exactly()
    {
        var readBack = RecordEquality.ReadAndSaveAgain(Save(Values), Catalog);
        Assert.True(readBack.Differences.Count == 0, string.Join("\n", readBack.Differences) + "\n" + readBack.Text);
    }

    [Fact]
    public void The_text_names_what_it_reads()
    {
        string text = RecordReader.Read(Save(Values), Catalog);
        Assert.StartsWith("object \"@Values\" as values {\n", text, StringComparison.Ordinal);
        Assert.Contains("  Position = float3(-0.0, 0.1, 1E-30)\n", text, StringComparison.Ordinal);
        Assert.Contains("  ValueField<int> as value_field { Value = -2147483648 }\n", text, StringComparison.Ordinal);
        Assert.Contains("  ValueField<int> as value_field_2\n  ValueCopy<int> { Source = @value_field.Value; Target = @value_field_2.Value }\n", text, StringComparison.Ordinal);
        Assert.Contains("  ValueField<float> { Value = 16777216 }\n", text, StringComparison.Ordinal);
        Assert.Contains("  ValueField<string> { Value = \"@handle\" }\n", text, StringComparison.Ordinal);
        Assert.Contains("  ValueField<Uri> { Value = \"https://example.com/a b\" }\n", text, StringComparison.Ordinal);
        Assert.Contains("  BoxCollider { Type = HapticSampler; Offset = float3(0, 1, 0) }\n", text, StringComparison.Ordinal);
        Assert.Contains("  slot \"Two Words\" as two_words {\n", text, StringComparison.Ordinal);
        Assert.Contains("  slot Empty\n", text, StringComparison.Ordinal);
        Assert.Contains("  space Game\n  DynamicVariableSpace { SpaceName = \"Strict\"; OnlyDirectBinding = true }\n", text, StringComparison.Ordinal);
        Assert.Contains("  var \"Game/Two Words\": Slot = @two_words\n  var Game/Score: int = 3 as score\n  var Game/Empty: float3\n", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\n  Name =", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Tag = null", text, StringComparison.Ordinal);
        Assert.Contains("  slot \"index\"\n", text, StringComparison.Ordinal);
        Assert.Contains("  DynamicValueVariable<int> { VariableName = \"Game/Kept\"; Value = 1; OverrideOnLink = true }\n", text, StringComparison.Ordinal);
    }

    // Enum.ToString joins the names of a flags value with ", "; the text joins them with "|".
    [Fact]
    public void A_flags_value_reads_back_as_its_names()
    {
        var catalogJson = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(RepositoryPaths.TestCatalog))!;
        catalogJson["types"]!["Sides"] = System.Text.Json.Nodes.JsonNode.Parse("""{"kind": "enum", "encoded": "[Test]Test.Sides", "values": ["Front", "Back", "Top"], "flags": true}""");
        var flagsCatalog = Resonite.Code.Catalogs.Catalog.Parse(catalogJson.ToJsonString());
        var outcome = Resonite.Objects.Saving.ObjectSaver.Build("object Faces { ValueField<Sides> { Value = Top | Front } }", flagsCatalog, Profile);
        Assert.False(outcome.Check.HasErrors, string.Join("\n", outcome.Check.Findings));
        var readBack = RecordEquality.ReadAndSaveAgain(outcome.Tree!, flagsCatalog);
        Assert.Empty(readBack.Differences);
        Assert.Contains("ValueField<Sides> { Value = Front | Top }", readBack.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_record_whose_ids_are_the_engines_reads_back_the_same()
    {
        var record = Save(File.ReadAllText(RepositoryPaths.Example("crate.rcode")));
        var renamed = WithFreshIds(record);
        Assert.NotEqual(Ids(record), Ids(renamed));
        var readBack = RecordEquality.ReadAndSaveAgain(renamed, Catalog);
        Assert.True(readBack.Differences.Count == 0, string.Join("\n", readBack.Differences));
    }

    [Fact]
    public void A_changed_value_is_a_difference()
    {
        var record = Save(Values);
        var changed = Save(Values.Replace("Value = 255", "Value = 254", StringComparison.Ordinal));
        var differences = RecordEquality.Differences(record, changed);
        Assert.Equal(["/Object/Components/Data/4/Data/Value/Data: 255 (Int32) became 254 (Int32)"], differences);
    }

    [Fact]
    public void Everything_the_text_cannot_say_is_refused_together()
    {
        var record = Save(Values);
        var root = Object(record);
        var components = ComponentData(root).ToList();
        ((DataTreeDictionary)components[5]["Value"])["Data"] = new DataTreeValue(double.NaN);
        ((DataTreeDictionary)components[7]["Value"])["Data"] = new DataTreeValue("@not a string");
        ((DataTreeDictionary)components[15]["Source"])["Data"] = new DataTreeValue("ffffffff-0000-0000-0000-00000000dead");
        ((DataTreeList)record["Types"]).Children[0] = new DataTreeValue("[FrooxEngine]FrooxEngine.NoSuchComponent");
        var refusal = Assert.Throws<RecordReadException>(() => RecordReader.Read(record, Catalog));
        Assert.Contains(refusal.Reasons, reason => reason.Contains("NoSuchComponent is not a component of the catalog", StringComparison.Ordinal));
        Assert.Contains(refusal.Reasons, reason => reason.Contains("NaN, which a literal cannot write", StringComparison.Ordinal));
        Assert.Contains(refusal.Reasons, reason => reason.Contains("is a string saved as a URL", StringComparison.Ordinal));
        Assert.Contains(refusal.Reasons, reason => reason.Contains("not in the record; the text reaches what an object does not hold through an external", StringComparison.Ordinal));
        Assert.Equal(4, refusal.Reasons.Count);
    }

    [Fact]
    public void A_member_the_catalog_does_not_know_is_refused()
    {
        var record = Save(Values);
        ComponentData(Object(record)).First().Add("NotAMember", Field("ffffffff-0000-0000-0000-000000000001", new DataTreeValue(1)));
        var refusal = Assert.Throws<RecordReadException>(() => RecordReader.Read(record, Catalog));
        Assert.Equal(["the object ValueField<uint>.NotAMember is not a member of the catalog's ValueField<uint>"], refusal.Reasons);
    }

    [Fact]
    public void An_enum_name_the_catalog_does_not_have_is_refused()
    {
        var record = Save(Values);
        var collider = ComponentData(Object(record)).Single(component => component.TryGet("Type", out _) && component.TryGet("Offset", out _));
        ((DataTreeDictionary)collider["Type"])["Data"] = new DataTreeValue("Static, Sideways");
        var refusal = Assert.Throws<RecordReadException>(() => RecordReader.Read(record, Catalog));
        Assert.Equal(["the object BoxCollider.Type holds Sideways, which the catalog's ColliderType does not have"], refusal.Reasons);
    }

    [Fact]
    public void A_type_saved_at_another_version_is_refused()
    {
        var record = Save(Values);
        ((DataTreeDictionary)record["TypeVersions"])["[FrooxEngine]FrooxEngine.BoxCollider"] = new DataTreeValue(99);
        var refusal = Assert.Throws<RecordReadException>(() => RecordReader.Read(record, Catalog));
        Assert.Equal(["the object BoxCollider was saved at type version 99 and the catalog's is 1; the engine would upgrade it on load, which the text cannot say"], refusal.Reasons);
    }

    [Fact]
    public void A_reference_to_a_list_item_is_refused()
    {
        var record = Save(File.ReadAllText(RepositoryPaths.Example("crate.rcode")));
        var components = ComponentData(Object(record)).ToList();
        var renderer = components.Single(component => component.TryGet("Materials", out _));
        string itemId = (string)((DataTreeValue)((DataTreeDictionary)((DataTreeList)FieldData(renderer, "Materials")).Children[0])["ID"]).Value!;
        ((DataTreeDictionary)renderer["Mesh"])["Data"] = new DataTreeValue(itemId);
        var refusal = Assert.Throws<RecordReadException>(() => RecordReader.Read(record, Catalog));
        Assert.Equal(["the object MeshRenderer.Mesh points at an item of Materials, which a reference in the text cannot name"], refusal.Reasons);
    }

    public static TheoryData<string> GltfFixtureNames() =>
        ["morph_target_weights", "default_pbr_factors", "occlusion_texture", "alpha_modes", "double_sided", "unlit", "normal_scale",
         "second_uv_set", "emissive_strength", "sampler_wrap_mode", "sampler_filter", "texture_transform"];

    [Theory]
    [MemberData(nameof(GltfFixtureNames))]
    public void A_gltf_package_reads_back_to_its_record(string fixture)
    {
        var gltfCatalog = Resonite.Code.Catalogs.Catalog.Load(GltfFixtures.Catalog);
        var (_, package) = GltfFixtures.Write(fixture, gltfCatalog, Profile);
        DataTreeDictionary record;
        using (var opened = Resonite.Assets.Packages.ResonitePackage.Open(package))
            record = opened.ReadMainTree();
        File.Delete(package);
        var readBack = RecordEquality.ReadAndSaveAgain(record, gltfCatalog);
        Assert.True(readBack.Differences.Count == 0, string.Join("\n", readBack.Differences) + "\n" + readBack.Text);
    }

    [Fact]
    public void The_command_line_reads_a_record_and_refuses_what_it_cannot_say()
    {
        string saved = Path.Combine(Path.GetTempPath(), $"read_command_{Guid.NewGuid():N}.brson");
        string text = Path.ChangeExtension(saved, ".rcode");
        try
        {
            var output = new StringWriter();
            var errors = new StringWriter();
            string[] catalog = ["--catalog", RepositoryPaths.TestCatalog];
            Assert.Equal(Resonite.Objects.Cli.Program.Saved, Resonite.Objects.Cli.Program.Run(["save", RepositoryPaths.Example("crate.rcode"), "--out", saved, "--profile", RepositoryPaths.Profile, .. catalog], output, errors));
            Assert.Equal(Resonite.Objects.Cli.Program.Saved, Resonite.Objects.Cli.Program.Run(["read", saved, "--out", text, .. catalog], output, errors));
            Assert.StartsWith("object \"Supply Crate\" {\n", File.ReadAllText(text), StringComparison.Ordinal);

            var record = DataTreeFile.Read(saved);
            ((DataTreeList)record["Types"]).Children[0] = new DataTreeValue("[FrooxEngine]FrooxEngine.NoSuchComponent");
            DataTreeFile.Write(saved, record);
            Assert.Equal(Resonite.Objects.Cli.Program.FoundErrors, Resonite.Objects.Cli.Program.Run(["read", saved, .. catalog], output, errors));
            Assert.Contains("NoSuchComponent is not a component of the catalog", errors.ToString(), StringComparison.Ordinal);
            Assert.Equal(Resonite.Objects.Cli.Program.Misuse, Resonite.Objects.Cli.Program.Run(["read", "crate.json", .. catalog], output, errors));
        }
        finally
        {
            File.Delete(saved);
            File.Delete(text);
        }
    }

    private static DataTreeDictionary Field(string id, DataTreeNode data)
    {
        var field = new DataTreeDictionary();
        field.Add("ID", new DataTreeValue(id));
        field.Add("Data", data);
        return field;
    }

    private static List<string> Ids(DataTreeDictionary record) =>
        [.. Slots(Object(record)).Select(slot => (string)((DataTreeValue)slot["ID"]).Value!)];

    // The record as the engine would give it ids: random Guids, the same one wherever the record repeats an id.
    private static DataTreeDictionary WithFreshIds(DataTreeDictionary record)
    {
        var fresh = new Dictionary<string, string>(StringComparer.Ordinal);
        DataTreeNode Rewrite(DataTreeNode node) => node switch
        {
            DataTreeDictionary dictionary => Copy(dictionary),
            DataTreeList list => CopyList(list),
            DataTreeValue { Value: string text } when Guid.TryParse(text, out _) =>
                new DataTreeValue(fresh.TryGetValue(text, out var id) ? id : fresh[text] = Guid.NewGuid().ToString()),
            _ => node,
        };
        DataTreeDictionary Copy(DataTreeDictionary dictionary)
        {
            var copy = new DataTreeDictionary();
            foreach (var (key, value) in dictionary.Children)
                copy.Add(key, Rewrite(value));
            return copy;
        }
        DataTreeList CopyList(DataTreeList list)
        {
            var copy = new DataTreeList();
            foreach (var item in list.Children)
                copy.Add(Rewrite(item));
            return copy;
        }
        return Copy(record);
    }
}
