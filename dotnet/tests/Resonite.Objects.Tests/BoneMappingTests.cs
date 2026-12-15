using Resonite.Objects.Avatars.BoneMapping;
using Resonite.Objects.Cli;

namespace Resonite.Objects.Tests;

/// <summary>The mapper on generated humanoids whose answer is known; the evidence tests require the score to fall when one kind is taken away.</summary>
public class BoneMappingTests
{
    public static TheoryData<string> Variants()
    {
        var data = new TheoryData<string>();
        foreach (string name in VariantOptions.Keys)
            data.Add(name);
        return data;
    }

    private static readonly Dictionary<string, NeutralSkeletonOptions> VariantOptions = new()
    {
        ["named"] = new(),
        ["suffixed"] = new() { Naming = NamingStyle.Suffixed },
        ["unnamed"] = new() { Naming = NamingStyle.Unnamed },
        ["unnamed facing back"] = new() { Naming = NamingStyle.Unnamed, YawDegrees = 180 },
        ["unnamed turned a quarter"] = new() { Naming = NamingStyle.Unnamed, YawDegrees = 90 },
        ["unnamed A-pose"] = new() { Naming = NamingStyle.Unnamed, ArmDropDegrees = 40 },
        ["unnamed Z-up"] = new() { Naming = NamingStyle.Unnamed, ZUp = true },
        ["unnamed turned root"] = new() { Naming = NamingStyle.Unnamed, TurnedRoot = true },
        ["unnamed right handed"] = new() { Naming = NamingStyle.Unnamed, RightHanded = true },
        ["unnamed with extras"] = new() { Naming = NamingStyle.Unnamed, Extras = true, Seed = 7 },
        ["suffixed with extras, A-pose, facing back"] = new() { Naming = NamingStyle.Suffixed, Extras = true, ArmDropDegrees = 35, YawDegrees = 180, Seed = 3 },
        ["named Z-up right handed with extras"] = new() { Extras = true, ZUp = true, RightHanded = true, Seed = 11 },
    };

    private static NeutralSkeleton Fixture(string variant) => NeutralSkeleton.Build(variant, VariantOptions[variant]);

    private static (int Correct, int Total, List<string> Misses) Score(NeutralSkeleton fixture, BipedMapping mapping)
    {
        var misses = fixture.Truth.Where(entry => mapping.NodeOf(entry.Key) != entry.Value)
            .Select(entry => $"{entry.Key}: expected {fixture.Skeleton.Nodes[entry.Value].Name}, got {(mapping.NodeOf(entry.Key) is { } node ? fixture.Skeleton.Nodes[node].Name : "nothing")}")
            .ToList();
        return (fixture.Truth.Count - misses.Count, fixture.Truth.Count, misses);
    }

    [Theory]
    [MemberData(nameof(Variants))]
    public void Every_bone_of_a_neutral_skeleton_is_found(string variant)
    {
        NeutralSkeleton fixture = Fixture(variant);
        BipedMapping mapping = BipedMapper.Map(fixture.Skeleton);
        (int correct, int total, List<string> misses) = Score(fixture, mapping);
        Assert.True(misses.Count == 0, $"{variant}: {correct}/{total}\n{string.Join("\n", misses)}");
        Assert.True(mapping.IsBiped);
        var extra = mapping.Bones.Keys.Where(bone => !fixture.Truth.ContainsKey(bone) && !bone.ToString().EndsWith("_Tip", StringComparison.Ordinal)).ToList();
        Assert.True(extra.Count == 0, $"{variant}: mapped bones the skeleton does not have: {string.Join(", ", extra)}");
    }

    [Fact]
    public void Structure_alone_finds_an_unnamed_skeleton_that_names_alone_cannot()
    {
        NeutralSkeleton fixture = Fixture("unnamed with extras");
        (int structure, int total, _) = Score(fixture, BipedMapper.Map(fixture.Skeleton, BoneEvidence.Structure));
        (int names, _, _) = Score(fixture, BipedMapper.Map(fixture.Skeleton, BoneEvidence.Names));
        Assert.Equal(total, structure);
        Assert.Equal(0, names);
    }

    [Fact]
    public void Structure_finds_what_a_partly_named_rig_leaves_unnamed()
    {
        // a common export: the body named, the fingers and the spine left as numbered bones
        NeutralSkeleton fixture = Fixture("suffixed with extras, A-pose, facing back");
        Skeleton partlyNamed = new(fixture.Skeleton.Name, fixture.Skeleton.Nodes.Select((node, index) =>
            node.Name.StartsWith("f_", StringComparison.Ordinal) || node.Name.StartsWith("thumb", StringComparison.Ordinal)
                || node.Name is "spine" or "chest" or "upper_chest" ? node with { Name = $"Bone.{index:D3}" } : node).ToList());
        var renamed = fixture with { Skeleton = partlyNamed };
        (int both, int total, List<string> misses) = Score(renamed, BipedMapper.Map(partlyNamed));
        (int names, _, _) = Score(renamed, BipedMapper.Map(partlyNamed, BoneEvidence.Names));
        Assert.True(both == total, string.Join("\n", misses));
        // 30 finger bones and 3 spine bones have no name to go by
        Assert.True(names <= total - 33, $"names alone scored {names}/{total}");
    }

    [Fact]
    public void Every_mapped_bone_carries_its_evidence_and_a_confidence()
    {
        NeutralSkeleton fixture = Fixture("suffixed");
        BipedMapping mapping = BipedMapper.Map(fixture.Skeleton);
        Assert.NotNull(mapping.Frame);
        foreach (MappedBone bone in mapping.Bones.Values)
        {
            Assert.NotEmpty(bone.Evidence);
            Assert.InRange(bone.Confidence, 0.0, 1.0);
        }
        Assert.Contains(mapping.Bones[BipedBone.LeftUpperArm].Evidence, line => line.StartsWith("structure:", StringComparison.Ordinal));
        Assert.Contains(mapping.Bones[BipedBone.LeftUpperArm].Evidence, line => line.StartsWith("name:", StringComparison.Ordinal));
    }

    [Fact]
    public void Body_proportions_reach_the_structure_costs()
    {
        NeutralSkeleton fixture = Fixture("unnamed");
        // a shoulder joint expected almost on the middle plane makes the clavicle the better upper arm
        var clavicleLike = new BodyProportions { ShoulderOut = new Proportion(0.05, 0.01) };
        BipedMapping skewed = BipedMapper.Map(fixture.Skeleton, BoneEvidence.Structure, clavicleLike);
        Assert.NotEqual(fixture.Truth[BipedBone.LeftUpperArm], skewed.NodeOf(BipedBone.LeftUpperArm));
        Assert.Equal(fixture.Truth.Count, Score(fixture, BipedMapper.Map(fixture.Skeleton, BoneEvidence.Structure, BodyProportions.Default)).Correct);
    }

    [Fact]
    public void Proportions_are_read_from_json_and_a_misspelt_one_is_refused()
    {
        BodyProportions read = BoneMappingJson.ReadProportions("{\"ArmToLeg\": {\"centre\": 0.7, \"spread\": 0.25}, \"AnkleHeightLow\": 0.02}");
        Assert.Equal(new Proportion(0.7, 0.25), read.ArmToLeg);
        Assert.Equal(0.02, read.AnkleHeightLow);
        Assert.Equal(BodyProportions.Default.ThighToShin, read.ThighToShin);
        Assert.Throws<FormatException>(() => BoneMappingJson.ReadProportions("{\"ArmToLegs\": {\"centre\": 0.7, \"spread\": 0.25}}"));
        Assert.Throws<FormatException>(() => BoneMappingJson.ReadProportions("{\"AnkleHeightLow\": 0.5}"));
    }

    [Fact]
    public void A_tree_with_no_body_is_not_a_biped()
    {
        var nodes = new List<SkeletonNode> { new("Root", -1, System.Numerics.Vector3.Zero, System.Numerics.Quaternion.Identity, System.Numerics.Vector3.One) };
        for (int index = 1; index < 12; index++)
            nodes.Add(new SkeletonNode($"Link{index}", index - 1, new System.Numerics.Vector3(0, 0.1f, 0), System.Numerics.Quaternion.Identity, System.Numerics.Vector3.One));
        BipedMapping mapping = BipedMapper.Map(new Skeleton("chain", nodes));
        Assert.False(mapping.IsBiped);
        Assert.NotEmpty(mapping.Notes);
    }

    [Fact]
    public void The_command_maps_a_skeleton_file()
    {
        NeutralSkeleton fixture = Fixture("unnamed A-pose");
        string directory = Path.Combine(Path.GetTempPath(), "bone-mapping-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string input = Path.Combine(directory, "figure.skeleton.json");
            File.WriteAllText(input, BoneMappingJson.WriteSkeleton(fixture.Skeleton));
            var output = new StringWriter();
            var errors = new StringWriter();
            Assert.Equal(0, Program.Run(["map-bones", input, "--out-dir", directory], output, errors));
            string written = Path.Combine(directory, "figure.mapping.json");
            var mapping = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(written))!;
            Assert.True((bool)mapping["biped"]!);
            Assert.Equal(fixture.Truth[BipedBone.LeftHand], (int)mapping["bones"]!["LeftHand"]!["node"]!);

            File.WriteAllText(input, "{\"nodes\": [{\"name\": \"a\", \"parent\": 5}]}");
            Assert.Equal(Program.Misuse, Program.Run(["map-bones", input, "--out-dir", directory], output, errors));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

}
