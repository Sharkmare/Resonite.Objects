using System.Numerics;
using System.Text.Json.Nodes;
using Resonite.Assets.DataTrees;
using Resonite.Code.Catalogs;
using Resonite.Code.Syntax;
using Resonite.Objects.AnimationLayers;
using Resonite.Objects.Atlas;
using Resonite.Objects.Avatars.BoneMapping;
using Resonite.Objects.Hands;
using Resonite.Objects.Import.Gltf;
using Resonite.Objects.Reading;
using Resonite.Objects.Saving;
using Resonite.Objects.Tests.Hands;
using Resonite.Objects.Uix;

namespace Resonite.Objects.Tests;

// An empty expectation means the number is saved.
public class NumberEdgeTests
{
    private static void Holds(string expected, Action write)
    {
        if (expected.Length == 0)
        {
            write();
            return;
        }
        var refused = Assert.ThrowsAny<Exception>(write);
        Assert.Contains(expected, refused.Message);
    }

    [Theory]
    [InlineData("Position = float3(1e39, 0, 0)", "error slot-property: Position: in float3(...): 1E+39 is past the range of a float")]
    [InlineData("Scale = 1e39", "error slot-property: Scale: 1E+39 is past the range of a float")]
    [InlineData("Position = float3(1e-50, 0, 0)", "")]
    [InlineData("Position = float3(1e400, 0, 0)", "error syntax: 1e400 is past the range of a double")]
    [InlineData("Rotation = euler(1e39, 0, 0)", "error slot-property: Rotation: in euler(...): 1E+39 is past the range of a float")]
    [InlineData("ValueField<float> { Value = -1e39 }", "ValueField<float>.Value is a float: -1E+39 is past the range of a float")]
    [InlineData("ValueField<double> { Value = 1e400 }", "error syntax: 1e400 is past the range of a double")]
    [InlineData("graph G {\n let n = ValueInput<float>(Value = 1e39)\n }", "ValueInput<float>.Value is a float: 1E+39 is past the range of a float")]
    [InlineData("Position = float3(16777217, -0.0, 1e-45)", "")]
    [InlineData("Position = float3(3.4028235e38, 0, 0)", "")]
    [InlineData("OrderOffset = 9223372036854775807", "")]
    [InlineData("ValueField<ulong> { Value = 18446744073709551615 }", "")]
    [InlineData("ValueField<double> { Value = 1e-300 }", "")]
    public void A_literal_is_saved_or_refused_by_its_member(string line, string expected) =>
        Holds(expected, () => SaveTestSupport.Save($"object Probe {{\n  {line}\n}}\n"));

    [Theory]
    [InlineData("Position = float3(-0.0, -0.0, -0.0)", "Position = float3(-0.0, -0.0, -0.0)")]
    [InlineData("ValueField<float> { Value = -0.0 }", "Value = -0.0")]
    [InlineData("ValueField<double> { Value = -0.0 }", "Value = -0.0")]
    [InlineData("ValueField<float2> { Value = float2(-0.0, -0.0) }", "Value = float2(-0.0, -0.0)")]
    [InlineData("ValueField<floatQ> { Value = floatQ(-0.0, -0.0, -0.0, 1) }", "Value = floatQ(-0.0, -0.0, -0.0, 1")]
    public void Negative_zero_read_from_a_record_is_written_and_saved_again_bit_for_bit(string line, string written)
    {
        var catalog = Catalog.Load(RepositoryPaths.TestCatalog);
        var first = SaveTestSupport.Save($"object Probe {{\n  {line}\n}}\n");
        var text = RecordReader.Read(first, catalog);

        Assert.Contains(written, text);
        Assert.Equal(NegativeZeroes(first), NegativeZeroes(SaveTestSupport.Save(text)));
    }

    private static int NegativeZeroes(DataTreeNode node) => node switch
    {
        DataTreeDictionary dictionary => dictionary.Children.Sum(pair => NegativeZeroes(pair.Value)),
        DataTreeList list => list.Children.Sum(NegativeZeroes),
        DataTreeValue { Value: double number } => number == 0 && double.IsNegative(number) ? 1 : 0,
        _ => 0,
    };

    [Theory]
    [InlineData("float", 1e39, "1E+39 does not fit a float")]
    [InlineData("float", double.NegativeInfinity, "the number is too large for a double")]
    [InlineData("double", double.PositiveInfinity, "the number is too large for a double")]
    [InlineData("float", 1e-50, "")]
    public void A_value_that_did_not_come_from_text_is_held_to_the_same_range(string type, double value, string expected) =>
        Holds(expected, () => RecordReader.Literal(new LiteralExpression(LiteralKind.Number, value, new SourcePosition(1, 1)), type,
            Catalog.Load(RepositoryPaths.TestCatalog)));

    [Fact]
    public void Negative_zero_and_the_largest_integers_are_saved_bit_for_bit()
    {
        var slot = SaveTestSupport.Object(SaveTestSupport.Save("object Probe {\n  Position = float3(-0.0, -0, -0.0)\n  OrderOffset = -9223372036854775808\n}\n"));
        var position = SaveTestSupport.Numbers(SaveTestSupport.FieldData(slot, "Position"));
        Assert.True(double.IsNegative(position[0]) && !double.IsNegative(position[1]) && double.IsNegative(position[2]));
        Assert.Equal(long.MinValue, ((DataTreeValue)SaveTestSupport.FieldData(slot, "OrderOffset")).Value);
    }

    [Theory]
    [InlineData("""{ "type": "text", "props": { "fontSize": 1e39 } }""", "props.fontSize: 1e39 does not fit a float")]
    [InlineData("""{ "type": "text", "props": { "fontSize": 1e-50 } }""", "")]
    [InlineData("""{ "type": "slider", "props": { "valueType": "int", "value": 2.5 } }""", "props.value: 2.5 cannot be held exactly by a int")]
    [InlineData("""{ "type": "slider", "props": { "valueType": "int", "max": 3000000000 } }""", "props.max: 3000000000 cannot be held")]
    [InlineData("""{ "type": "slider", "props": { "valueType": "long", "max": 1e19 } }""", "props.max: 1E+19 cannot be held")]
    [InlineData("""{ "type": "slider", "props": { "valueType": "float", "max": 1e39 } }""", "props.max: 1E+39 cannot be held")]
    [InlineData("""{ "type": "slider", "props": { "valueType": "double", "max": 1e400 } }""", "props.max: 1e400 does not fit a double")]
    [InlineData("""{ "type": "progressBar", "props": { "value": 1.5 } }""", "props.value 1.5 is outside 0 to 1")]
    [InlineData("""{ "type": "progressBar", "props": { "value": 1 } }""", "")]
    [InlineData("""{ "type": "slider", "props": { "valueType": "int", "value": -2147483648, "max": 2147483647 } }""", "")]
    public void A_ui_prop_is_written_or_refused_by_element_and_prop(string element, string expected) =>
        Holds(expected, () => UixWriter.Write(UixSpec.Parse($$"""{ "spec": { "type": "canvas", "props": {}, "children": [ {{element}} ] } }""")));

    [Theory]
    [InlineData(1e-39f, "mask weight 1E-39 for Shoulder is too small")]
    [InlineData(float.NaN, "mask weight NaN for Shoulder is outside 0 to 1")]
    [InlineData(1e-30f, "")]
    [InlineData(0f, "")]
    public void A_mask_weight_is_written_or_refused_by_layer_and_bone(float weight, string expected) =>
        Holds(expected, () => LayerStackText.Write(LayerFixtures.Stack(new Dictionary<string, float> { ["Shoulder"] = weight, ["Elbow.Rotation"] = 0.5f }),
            clip => $"packdb:///{clip.Name}"));

    [Theory]
    [InlineData(""" "weight": 1e39 """, "layer Reach: weight 1e39 does not fit a float")]
    [InlineData(""" "weight": 1e-50 """, "")]
    [InlineData(""" "mask": { "Arm": 1e-50 } """, "")]
    public void A_layer_spec_number_is_refused_by_layer(string member, string expected) =>
        Holds(expected, () => ReadSpec($$"""{ "name": "n", "space": "s", "bones": [], "layers": [ { "name": "Reach", "blend": "override", "clip": "c.animx", {{member}} } ] }"""));

    [Fact]
    public void A_bone_rest_transform_in_a_layer_spec_is_refused_by_bone() =>
        Holds("bone Arm: position 1e39 does not fit a float",
            () => ReadSpec("""{ "name": "n", "space": "s", "bones": [ { "name": "Arm", "position": [0, 1e39, 0] } ] }"""));

    private static void ReadSpec(string json)
    {
        string directory = Directory.CreateTempSubdirectory("number_edges_").FullName;
        try
        {
            string path = Path.Combine(directory, "stack.json");
            File.WriteAllText(path, json);
            File.WriteAllBytes(Path.Combine(directory, "c.animx"), Resonite.Assets.Animations.AnimXFormat.ToArray(LayerFixtures.Stack().BaseClip!));
            LayerStackSpec.Read(path);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData(float.PositiveInfinity, "the height is a positive number, not Infinity")]
    [InlineData(0f, "the height is a positive number, not 0")]
    [InlineData(float.MaxValue, "gives a picture Infinity wide")]
    [InlineData(1f, "")]
    public void An_atlas_height_is_written_or_refused(float height, string expected)
    {
        var options = new AtlasObjectOptions { Height = height };
        string image = AtlasFixtures.Images[0];
        Holds(expected, () => File.Delete(AtlasFixtures.Write(image, SaveTestSupport.Profile, options).Package));
    }

    [Theory]
    [InlineData("""[0, 1e39, 0]""", "node 1 (child) position: 1e39 does not fit a float")]
    [InlineData("""[0, 1e-50, 0]""", "")]
    [InlineData("""[0, 1e30, 0]""", "node 1 (child): its position")]
    [InlineData("""[0, 0, 0]""", "")]
    public void A_skeleton_coordinate_is_mapped_or_refused_by_node(string position, string expected) =>
        Holds(expected, () => BipedMapper.Map(BoneMappingJson.ReadSkeleton(
            $$"""{ "nodes": [ { "name": "root" }, { "name": "child", "parent": 0, "position": {{position}} } ] }""")));

    [Theory]
    [InlineData("""{ "ArmToLeg": { "centre": 1e400, "spread": 0.2 } }""", "proportion ArmToLeg: centre Infinity")]
    [InlineData("""{ "EyeApart": { "centre": 0.2, "spread": 1e400 } }""", "proportion EyeApart: spread Infinity")]
    [InlineData("""{ "AnkleHeightHigh": 1e400 }""", "proportion AnkleHeightHigh: Infinity is not a finite number")]
    [InlineData("""{ "ArmToLeg": { "centre": 0.6, "spread": 0.2 } }""", "")]
    public void A_proportion_is_used_or_refused_by_name(string proportions, string expected) =>
        Holds(expected, () => BipedMapper.Map(Humanoid(), proportions: BoneMappingJson.ReadProportions(proportions)));

    [Fact]
    public void A_proportion_built_in_code_with_no_spread_is_refused_by_name() =>
        Holds("proportion ArmToLeg: spread 0 is not above 0",
            () => BipedMapper.Map(Humanoid(), proportions: BodyProportions.Default with { ArmToLeg = new Proportion(0.6, 0) }));

    private static Resonite.Objects.Avatars.BoneMapping.Skeleton Humanoid() => NeutralSkeleton.Build("probe", new NeutralSkeletonOptions()).Skeleton;

    [Theory]
    [InlineData("nodes", "translation", "[1e39, 0, 0]", ": translation is 1e39, past the range of a float")]
    [InlineData("nodes", "scale", "[1, 1e-50, 1]", "")]
    [InlineData("materials", "emissiveFactor", "[1e400, 0, 0]", ": emissiveFactor is 1e400")]
    [InlineData("nodes", "extras", """{ "id": 1e400 }""", "")]
    [InlineData("accessors", "max", "[1.7976931348623157e308, 0, 0]", "")]
    [InlineData("cameras", "perspective", """{ "yfov": 1e400 }""", "")]
    public void A_gltf_number_is_read_or_refused_by_path(string list, string member, string value, string expected)
    {
        string path = GltfFixtures.Variant(list == "materials" ? "texture_transform" : "clean_triangle", file =>
        {
            if (file[list] is null)
                file[list] = new JsonArray(new JsonObject());
            file[list]![0]![member] = JsonNode.Parse(value);
        });
        try
        {
            Holds(expected, () => File.Delete(GltfFixtures.WriteFile(path, Resonite.Code.Catalogs.Catalog.Load(GltfFixtures.Catalog), SaveTestSupport.Profile).Path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void An_animation_whose_frames_all_last_no_time_is_refused()
    {
        byte[] gif = File.ReadAllBytes(AtlasFixtures.PathOf("gif/pillow_four_frames.gif"));
        for (int at = 0; at + 7 < gif.Length; at++)
            if (gif[at] == 0x21 && gif[at + 1] == 0xF9 && gif[at + 2] == 4)
                gif[at + 4] = gif[at + 5] = 0;
        string image = Path.Combine(Path.GetTempPath(), $"still_{Guid.NewGuid():N}.gif");
        string package = Path.ChangeExtension(image, ObjectSaver.PackageExtension);
        File.WriteAllBytes(image, gif);
        try
        {
            Holds("every frame has a delay of 0", () => AtlasObjectWriter.Write(image, package,
                Resonite.Code.Catalogs.Catalog.Load(AtlasFixtures.Catalog), SaveTestSupport.Profile));
        }
        finally
        {
            File.Delete(image);
            File.Delete(package);
        }
    }

    [Theory]
    [InlineData(0.5, "texCoord 0.5 is not a UV set index")]
    [InlineData(0.0, "")]
    public void A_texture_coordinate_set_is_used_or_refused_by_material(double texCoord, string expected) =>
        HoldsPackage(expected, "texture_transform", new GltfPackageOptions(), file => file["materials"]![0]!["pbrMetallicRoughness"]!["baseColorTexture"]!["texCoord"] = texCoord);

    [Theory]
    [InlineData(1e38, "intensity 1E-10 normalizes to 0")]
    [InlineData(2.0, "")]
    public void A_light_is_normalized_or_refused_by_name(double brightest, string expected) =>
        HoldsPackage(expected, "clean_triangle", new GltfPackageOptions { NormalizeLightIntensity = true, LightLosses = GltfLightText.LossNames.ToHashSet() }, file =>
        {
            file["extensions"] = new JsonObject
            {
                ["KHR_lights_punctual"] = new JsonObject
                {
                    ["lights"] = new JsonArray(new JsonObject { ["type"] = "point", ["intensity"] = 1e-10 }, new JsonObject { ["type"] = "point", ["intensity"] = brightest }),
                },
            };
            file["extensionsUsed"] = new JsonArray("KHR_lights_punctual");
            file["nodes"]![0]!["extensions"] = new JsonObject { ["KHR_lights_punctual"] = new JsonObject { ["light"] = 0 } };
        });

    [Fact]
    public void A_number_in_a_material_extension_left_at_the_default_is_not_read() =>
        HoldsPackage("", "texture_transform", new GltfPackageOptions { LeaveAtEngineDefault = new HashSet<string> { GltfFindings.MaterialExtension } },
            file => file["materials"]![0]!["extensions"] = new JsonObject { ["KHR_materials_clearcoat"] = new JsonObject { ["clearcoatFactor"] = JsonNode.Parse("1e400") } });

    [Fact]
    public void A_number_in_a_material_no_mesh_uses_is_not_read() =>
        HoldsPackage("", "texture_transform", new GltfPackageOptions(),
            file => file["materials"]!.AsArray().Add(new JsonObject { ["emissiveFactor"] = JsonNode.Parse("[1e400, 0, 0]") }));

    private static void HoldsPackage(string expected, string fixture, GltfPackageOptions options, Action<JsonObject> change)
    {
        string path = GltfFixtures.Variant(fixture, change);
        try
        {
            Holds(expected, () => File.Delete(GltfFixtures.WriteFile(path, Resonite.Code.Catalogs.Catalog.Load(GltfFixtures.Catalog), SaveTestSupport.Profile, options).Path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(double.NaN, 0.025, "the depth tolerance NaN is not a finite number")]
    [InlineData(0.001, 0.0, "the tune step 0 is not above 0")]
    [InlineData(0.001, double.PositiveInfinity, "the tune step Infinity is not a finite number")]
    [InlineData(0.001, 0.025, "")]
    public void A_finger_fit_option_is_used_or_refused_by_name(double depthTolerance, double tuneStep, string expected)
    {
        var hand = new NeutralHand();
        var fitter = new FingerCurlFitter(hand.Skeleton, hand.Mesh, [hand.Rig(HandSide.Right)]);
        Holds(expected, () => fitter.Fit(new FingerCurlOptions { DepthTolerance = depthTolerance, TuneStep = tuneStep }));
    }
}
