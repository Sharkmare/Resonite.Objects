using Resonite.Assets.Animations;
using Resonite.Assets.DataTrees;
using Resonite.Assets.Packages;
using Resonite.Assets.Values;
using Resonite.Code.Catalogs;
using Resonite.Objects.AnimationLayers;
using Resonite.Objects.Saving;
using static Resonite.Objects.Tests.SaveTestSupport;

namespace Resonite.Objects.Tests;

public class LayerStackTests
{
    private static readonly Resonite.Code.Catalogs.Catalog LayerCatalog = Resonite.Code.Catalogs.Catalog.Load(LayerFixtures.Catalog);

    private static string Text(LayerStack stack) => LayerStackText.Write(stack, clip => $"packdb:///{clip.Name.ToLowerInvariant()}");

    [Fact]
    public void The_fixture_stack_writes_text_that_checks()
    {
        string text = Text(LayerFixtures.Stack());
        var outcome = ObjectSaver.Build(text, LayerCatalog, Profile);
        Assert.False(outcome.Check.HasErrors, string.Join("\n", outcome.Check.Findings) + "\n" + text);
    }

    [Fact]
    public void Each_layer_gets_its_weight_variable_in_the_space()
    {
        string text = Text(LayerFixtures.Stack());
        Assert.Contains("space Arm", text);
        Assert.Contains("var Arm/ReachWeight: float = 1 as weight_0", text);
        Assert.Contains("var Arm/BraceWeight: float = 0 as weight_1", text);
    }

    [Fact]
    public void A_channel_out_of_the_mask_gets_no_stage_and_its_track_no_field()
    {
        string text = Text(LayerFixtures.Stack());
        // Reach's tracks are Shoulder.Rotation, Elbow.Rotation, Elbow.Position, Wrist.Rotation; the mask keeps the first two
        Assert.Contains("Animator as animator_0 { Clip = @clip_0; Fields = [@override_0_0_rotation.TargetMax, @override_0_1_rotation.TargetMax, null, null] }", text);
        Assert.DoesNotContain("override_0_2_", text);
        Assert.DoesNotContain("override_0_1_position", text);
    }

    [Fact]
    public void A_mask_weight_scales_the_layer_weight_through_SourceMax()
    {
        string text = Text(LayerFixtures.Stack());
        Assert.Contains("LinearRotationMapper as override_0_1_rotation { Source = @weight_0.Value; SourceMin = 0; SourceMax = 2;", text);
        Assert.Contains("LinearRotationMapper as override_0_0_rotation { Source = @weight_0.Value; SourceMin = 0; SourceMax = 1;", text);
    }

    [Fact]
    public void Every_mapper_has_reverse_mapping_off()
    {
        string text = Text(LayerFixtures.Stack());
        int mappers = text.Split("Mapper", StringSplitOptions.None).Length - 1;
        int off = text.Split("AllowReverseMapping = false", StringSplitOptions.None).Length - 1;
        Assert.True(mappers > 0);
        Assert.Equal(mappers, off);
    }

    [Fact]
    public void Overrides_on_one_channel_chain_from_the_base_to_the_bone()
    {
        string text = Text(LayerFixtures.Stack());
        // the shoulder: the base clip writes Reach's value below, Reach writes Brace's, Brace writes the bone
        Assert.Contains("Animator as animator_base { Clip = @clip_base; Fields = [@override_0_0_rotation.TargetMin, ", text);
        Assert.Contains("LinearRotationMapper as override_0_0_rotation { Source = @weight_0.Value; SourceMin = 0; SourceMax = 1; TargetMin = floatQ(", text);
        Assert.Contains("Clamp = true; Target = @override_1_0_rotation.TargetMin }", text);
        Assert.Contains("Clamp = true; Target = @bone_0.Rotation }", text);
        // Brace's shoulder at mask weight one half
        Assert.Contains("LinearRotationMapper as override_1_0_rotation { Source = @weight_1.Value; SourceMin = 0; SourceMax = 2;", text);
    }

    [Fact]
    public void The_package_holds_each_clip_as_AnimX_and_the_providers_name_them()
    {
        string path = TempPath(ObjectSaver.PackageExtension);
        try
        {
            var result = LayerStackPackageWriter.Write(LayerFixtures.Stack(), path, LayerCatalog, Profile);
            using var package = ResonitePackage.Open(path);
            var urls = System.Text.RegularExpressions.Regex.Matches(result.Text, "URL = \"(packdb:///[^\"]+)\"").Select(match => match.Groups[1].Value).ToList();
            Assert.Equal(3, urls.Count);
            Assert.Equal(3, urls.Distinct().Count());
            var names = urls.Select(url => AnimXFormat.Read(new MemoryStream(package.ReadAsset(PackageLayout.SignatureFromUrl(url)!))).Name).Order().ToArray();
            Assert.Equal(new[] { "Base", "Brace", "Reach" }, names);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("track", "no bone has this name")]
    [InlineData("member", "a track here writes Position, Rotation or Scale")]
    [InlineData("type", "and Rotation takes")]
    [InlineData("mask", "which its clip does not animate")]
    [InlineData("maskEmpty", "its mask leaves none of its clip's channels")]
    [InlineData("weight", "is outside 0 to 1")]
    [InlineData("duplicate", "two layers have this name")]
    [InlineData("space", "a dynamic variable space name")]
    [InlineData("parent", "is not a bone of the rig")]
    public void A_stack_that_cannot_be_written_is_refused_with_the_reason(string fault, string reason)
    {
        var stack = LayerFixtures.Stack();
        var layers = stack.Layers.ToList();
        var bones = stack.Bones.ToList();
        string space = stack.Space;
        switch (fault)
        {
            case "track": layers[1].Clip.Tracks[0].Node = "Tail"; break;
            case "member": layers[1].Clip.Tracks[0].Property = "Enabled"; break;
            case "type":
                var wrong = new CurveTrack<Float3> { Node = "Wrist", Property = "Rotation" };
                wrong.Insert(0, RigBone.Zero);
                layers[1].Clip.Tracks[0] = wrong;
                break;
            case "mask": layers[0] = layers[0] with { Mask = new Dictionary<string, float> { ["Shoulder.Scale"] = 1 } }; break;
            case "maskEmpty": layers[0] = layers[0] with { Mask = new Dictionary<string, float> { ["Shoulder"] = 0 } }; break;
            case "weight": layers[1] = layers[1] with { Weight = 1.5f }; break;
            case "duplicate": layers[1] = layers[1] with { Name = "Reach" }; break;
            case "space": space = "Arm/Left"; break;
            case "parent": bones[2] = bones[2] with { Parent = "Forearm" }; break;
        }
        var exception = Assert.Throws<LayerStackException>(() => Text(stack with { Layers = layers, Bones = bones, Space = space }));
        Assert.Contains(exception.Problems, problem => problem.Contains(reason, StringComparison.Ordinal));
    }

    [Fact]
    public void The_command_line_writes_a_spec_as_the_writer_does_and_refuses_a_bad_one()
    {
        string folder = Path.Combine(Path.GetTempPath(), $"resonite-objects-layers-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(folder, "clips"));
        try
        {
            var stack = LayerFixtures.Stack();
            AnimXFormat.Write(Path.Combine(folder, "clips", "base.animx"), stack.BaseClip!);
            foreach (var layer in stack.Layers)
                AnimXFormat.Write(Path.Combine(folder, "clips", layer.Name.ToLowerInvariant() + ".animx"), layer.Clip);
            string Bone(RigBone bone) =>
                $"{{\"name\": \"{bone.Name}\", \"parent\": {(bone.Parent is null ? "null" : $"\"{bone.Parent}\"")}, " +
                $"\"position\": [{Number(bone.Position.X)}, {Number(bone.Position.Y)}, {Number(bone.Position.Z)}], " +
                $"\"rotation\": [{Number(bone.Rotation.X)}, {Number(bone.Rotation.Y)}, {Number(bone.Rotation.Z)}, {Number(bone.Rotation.W)}]}}";
            string spec = $$"""
                {
                  "name": "Layered Arm", "space": "Arm",
                  "bones": [{{string.Join(", ", stack.Bones.Select(Bone))}}],
                  "base": "clips/base.animx",
                  "layers": [
                    { "name": "Reach", "blend": "override", "clip": "clips/reach.animx", "mask": { "Shoulder": 1, "Elbow.Rotation": 0.5 } },
                    { "name": "Brace", "blend": "override", "clip": "clips/brace.animx", "weight": 0, "mask": { "Wrist": 1, "Shoulder": 0.5 } }
                  ]
                }
                """;
            File.WriteAllText(Path.Combine(folder, "arm.json"), spec);
            string braceBlend = "\"name\": \"Brace\", \"blend\": \"override\"";
            File.WriteAllText(Path.Combine(folder, "bad.json"), spec.Replace(braceBlend, braceBlend.Replace("override", "multiply"), StringComparison.Ordinal));
            File.WriteAllText(Path.Combine(folder, "additive.json"), spec.Replace(braceBlend, braceBlend.Replace("override", "additive"), StringComparison.Ordinal));
            string package = Path.Combine(folder, "arm.resonitepackage"), text = Path.Combine(folder, "arm.rcode");
            string[] common = ["--profile", RepositoryPaths.Profile, "--catalog", LayerFixtures.Catalog];
            var output = new StringWriter();
            var errors = new StringWriter();

            Assert.Equal(Cli.Program.Saved, Cli.Program.Run(["layers", Path.Combine(folder, "arm.json"), "--out", package, "--text", text, .. common], output, errors));
            // the spec read from JSON and AnimX files writes the same object as the stack built in memory
            Assert.Equal(Normalized(Text(stack)), Normalized(File.ReadAllText(text)));
            Assert.Equal(Cli.Program.FoundErrors, Cli.Program.Run(["layers", Path.Combine(folder, "bad.json"), "--out", Path.Combine(folder, "bad.resonitepackage"), .. common], output, errors));
            Assert.Contains("blend is override, not multiply", errors.ToString());
            // additive layers are planned: the spec names them and the writer refuses them until they are written
            Assert.Equal(Cli.Program.FoundErrors, Cli.Program.Run(["layers", Path.Combine(folder, "additive.json"), "--out", Path.Combine(folder, "additive.resonitepackage"), .. common], output, errors));
            Assert.Contains("additive layers are planned and not written yet", errors.ToString());
            Assert.Equal(Cli.Program.Misuse, Cli.Program.Run(["layers", Path.Combine(folder, "arm.json"), "--out", Path.Combine(folder, "arm.brson"), .. common], output, errors));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static string Number(float value) => value.ToString("R", System.Globalization.CultureInfo.InvariantCulture);

    // clip URLs differ between the two writers (signatures against names), the rest must not
    private static string Normalized(string text) => System.Text.RegularExpressions.Regex.Replace(text, "URL = \"[^\"]*\"", "URL = \"clip\"");

    [Fact]
    public void The_record_drives_each_bone_member_from_exactly_one_stage()
    {
        string text = Text(LayerFixtures.Stack());
        var outcome = ObjectSaver.Build(text, LayerCatalog, Profile);
        Assert.False(outcome.Check.HasErrors, string.Join("\n", outcome.Check.Findings));
        // every bone member any clip animates appears as a sink exactly once
        foreach (var (bone, index) in LayerFixtures.Bones.Select((bone, index) => (bone, index)))
            foreach (string member in new[] { "Position", "Rotation", "Scale" })
            {
                int writers = System.Text.RegularExpressions.Regex.Matches(text, $"@bone_{index}\\.{member}\\b").Count;
                Assert.True(writers <= 1, $"{bone.Name}.{member} has {writers} writers");
            }
    }
}
